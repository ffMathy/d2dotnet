# D2Dotnet architecture: the library knows HOW, the bot says WHAT

This is the design a team implements from. It replaces the SampleBot's god class (`Bot.cs`, 5,146 lines) and its
static state with a layered automation library. A bot written on that library states only what it wants: complete
every quest on every difficulty, with any character class. The library supplies the methods that do it (walk to an
NPC, obtain a runeword, complete an act) and the strategy roles a user can replace through dependency injection.

The design starts from the proposal the judges scored highest overall, the five-layer one. It takes in the best
ideas of the supervisor-first and incremental proposals and fixes every flaw the judges found. The section
[What changed from the proposals](#13-what-changed-from-the-proposals) lists each flaw and its fix.

Contents:

1. [Goals](#1-goals)
2. [Principles](#2-principles)
3. [Projects and namespaces](#3-projects-and-namespaces)
4. [The public API a bot writer sees](#4-the-public-api-a-bot-writer-sees)
5. [Strategy interfaces](#5-strategy-interfaces)
6. [Any character class](#6-any-character-class)
7. [Supervisor and cancellation](#7-supervisor-and-cancellation)
8. [State](#8-state)
9. [The SampleBot after](#9-the-samplebot-after)
10. [The whole system](#10-the-whole-system)
11. [Docs site and README](#11-docs-site-and-readme)
12. [Migration plan](#12-migration-plan)
13. [What changed from the proposals](#13-what-changed-from-the-proposals)

---

## 1. Goals

| # | Goal | Measured by |
|---|------|-------------|
| G1 | **High reuse, patterns where they fit.** One home for each piece of knowledge. | The map's 14 cross-file duplications each collapse to one type: 7 copies of teleport-else-walk, 4 copies of grid fitting, 5 NPC tables, 2 potion paths, 6 new-game paths, 3 skill-bind lists, 7 caster predicates that disagree, and about 12 ad hoc files. |
| G2 | **Easy to understand.** A newcomer learns one picture. | Five layers and one rule: a layer calls only the layers below it. The folder tree is the architecture. No file of the automation, the overlay, the tools or the bot over 800 lines (`FileSizeTests`); the core library's map engine is a line-for-line port, kept as its source is. |
| G3 | **The library holds the HOW, the bot the WHAT.** | The SampleBot is under 400 lines: its composition root, its options and two small activities. Everything the map tags `kind: capability` is in the library. |
| G4 | **Idiomatic .NET DI.** Users inject their own strategies. | `services.AddD2Automation()` registers every default with `TryAdd`/`TryAddEnumerable`, so a user's registration wins. Async APIs take `CancellationToken` last. Waits go through `TimeProvider`; logs through `ILogger<T>`. |
| G5 | **Any character class**, the Warlock included. | One `CharacterProfile` record per build, with profiles for all 8 classes. A class nobody wrote a profile for still plays through `GenericProfile`. No `CharacterClass.Sorceress` test survives outside `Profiles/Sorceress.cs`. |
| G6 | **A docs site and a show-first README.** | DocFX on GitHub Pages; the README opens with a 15-line sample and a full mermaid diagram. |
| G7 | **The bot keeps playing throughout.** | Every migration stage ends with a building solution and a live `--trail` run, with screenshots, of the behaviour the stage touched. The comments that record hundreds of hard-won fixes move with their code. |

Non-goals: online play, a NIP pickit as the default (`KeepPolicy` is a class tuned by what it is
made with), and a utility AI that picks the next activity (one's own `IActivitySelector` may be one).

## 2. Principles

1. **Layers with one rule.** L1 World, L2 Steps, L3 Actions, L4 Activities, L5 Goals. A layer may use only the
   layers below it, plus the cross-cutting namespaces (`Characters`, `Diagnostics`, `Persistence`), which depend on
   nothing above L1. `LayeringTests` checks the `using` directives of each folder the way `NoRealInputTests` checks
   input APIs.
2. **Reads have no side effects.** `IGameState` only reads. Anything that reacts to what was read (the End key,
   death, area arrival, the stuck watchdog, potions) runs in `IHeartbeat.Beat()`, a call with its own name made at
   named safe points. Today `Bot.Player()` (Bot.cs:104-128) hides those reactions inside a read. That coupling goes,
   with its behaviour unchanged.
3. **One wait primitive.** Every wait is an `IGameClock` call: `Sleep`, `DelayAsync` or `UntilAsync`. It measures
   itself and logs Idle and Slow lines over 200 ms, so the CLAUDE.md delay rule is visible in the log and testable
   with `FakeTimeProvider`. `Thread.Sleep` and a bare `Task.Delay` are banned in the automation projects by
   `BannedApiAnalyzers`. The same ban holds `SetCursorPos`, `SendInput`, `mouse_event`, `keybd_event`,
   `SetForegroundWindow` and `SetFocus` (as P/Invokes, through the repository's own analyzer and
   `analyzers/rules/BannedNativeImports.txt`, stage 4), which complements `NoRealInputTests` at compile time.
4. **One input writer.** The bot thread is the only code that sends input. Reflexes (potions) run at safe points on
   that thread, never on a parallel thread. That keeps today's proven timing and the hook's single Shift and hover
   state.
5. **Units are targeted through memory.** `IUnitTargeter.InteractAsync` writes the unit into the game's
   hovered-unit record while the click goes (today `ClickTargets.Interact`). `ScreenSearchTargeter` is registered
   only when no hook is installed. With the hook in, nothing searches the screen for a unit.
6. **An interface only where it earns one.** A type becomes an interface when (a) it differs by class or build,
   (b) a user is expected to swap it, or (c) it already has two implementations. Otherwise it is a sealed class,
   tuned through an options record where a number is worth tuning (`RetreatOptions`, `ArrivalOptions`, `TeleportOptions`...). This
   keeps the vocabulary to the roles of [section 5](#5-strategy-interfaces) and the small ones a lower layer asks a higher one
   by (section 3.2), each with a reason to exist.
7. **Class is data plus small roles, never a subclass.** A `CharacterProfile` record (skill table, combat style,
   buffs, summons, build plan, mercenary plan, belt layout, gear weights, survival overrides) is read by the
   default roles. Code is written only for mechanics a table cannot express: Meteor tactics, hammer angles, trap
   placement, Warlock demons.
8. **Defaults are today's tuned numbers.** Every threshold the SampleBot learned from a death or a stall (the leave
   levels 25/40/50, the 70% act-boss retreat, kite 40/10/20/6/3, the teleport reach 40/34) becomes a library
   default in an options record, with the comment that explains it. The Sorceress profile reproduces today's
   tables exactly; golden tests prove it.
9. **Move first, reshape second.** Code moves verbatim with its comments. A behaviour change is never part of a
   move. It is its own commit, prefixed `behaviour:`, with its own live proof. A rewritten decision runs in shadow
   mode first: it logs what it would have done beside what the old code did, and it takes over only after a run
   in which they agree.
10. **Explicit lifetimes, no mutable statics.** Every piece of state is a process singleton, character state
    (persisted), the game's (kept by a singleton and cleared by the `IGameLifecycleHandler`s on entering a new game;
    only her `CharacterContext` and profile are in a DI scope per game) or local to one call (a plain object such as
    `WalkSession`).
    `NoMutableStaticsTests` fails the build on a static field that is not readonly, or a static readonly field of a
    mutable collection type or with a mutable collection behind a read-only interface.
11. **Interrupts stay exceptions, and are never swallowed.** `LowLife`, `NeedTown`, `TooDangerous`, `Died`, `Stuck`
    and `Stopped` become the public `AutomationInterruptedException` family. Hundreds of fixes are written around
    throwing them from deep inside walks and fights. `NoSwallowedInterruptsTests` scans the automation sources: any
    `catch (Exception` must carry `when (e is not AutomationInterruptedException)`. Only `IInterruptHandler`s catch
    them.
12. **Observability through events.** Library code never takes a screenshot or draws on the overlay. It publishes
    typed events (`AreaEntered`, `ActivityStarted`, `CharacterDied`, `CharacterStuck`, `LogWritten`, and `KeyMoment` for
    what is worth a picture: a boss found or killed, a quest done). `ProofTrail`, the overlay and the log subscribe. Every activity choice and every town task
    carries a reason string in plain words, for the panel and the log (CLAUDE.md: name things as a player would,
    never a coordinate or an id).

## 3. Projects and namespaces

### 3.1 Projects

| Project | TFM | Depends on | Packable | Holds |
|---------|-----|-----------|----------|-------|
| `src/D2Dotnet` | net10.0 | nothing | yes | **Facts only** (unchanged rule: no third-party deps, AOT-safe). It gains the pure game knowledge now misplaced in the SampleBot: `ItemGrid`, `TownNpcs`, `CubeRecipes`, `SkillTraits`, `MonsterTraits`, `RunewordCatalog`, `TreasureClassOdds`, `QuestStatus.IsGoalMet`, `MapGrid.LargestRegion/ReachableFrom`, `MapLevel.FindPreset`, inventory extensions, `IProcessMemoryWriter`, `IGameOffsetsStore` + `GameOffsets.LoadOrScan`. |
| `src/D2Dotnet.Automation` | net10.0 | D2Dotnet, Microsoft.Extensions.Logging.Abstractions | yes (0.x preview) | The five layers, every role interface and default, the profiles of the 8 classes, the quests of the 5 acts. OS-neutral: input only through `IGameInput`/`IUnitTargeter`/`IInputHook`, so it builds and tests on Linux CI. |
| `src/D2Dotnet.Automation.Windows` | net10.0-windows | D2Dotnet.Automation, M.E.DependencyInjection.Abstractions (for its `IServiceCollection` extensions: `AddWindowsGameInput`, `AddAttachedGame`) | yes | The only Win32 input code: `InputHook.cs` (same file name, so `NoRealInputTests.cs:39`'s exemption holds), `WindowMessageInput`, `HoveredUnitOverride`, `MemoryUnitTargeter`, `ScreenSearchTargeter`, `GameWindow` (with its projection), `GameWindowAim`, `UnitClicks`, `SkillSelection`, `GameScreenshots`, `EndKey`, `StallDiagnostics`, `GameAttachment` (the game started, attached and hooked; `AddAttachedGame`), `ProcessMemoryWriter`, `ProcessTuning`, `Interop` (merged P/Invoke). |
| `src/D2Dotnet.Extensions.DependencyInjection` | net10.0 | D2Dotnet.Automation, M.E.DependencyInjection.Abstractions, M.E.Logging | yes | `AddD2Dotnet`, `AddD2Automation` (every role of the library, all `TryAdd`), `AddCharacterProfiles`, `AddCharacterProfile`, `GameScopeFactory`, `CurrentGame`; round a run (stage 69) `AddRunLog`, `AddGameEntrance`, `AddGameWatchers`, `AddProofTrail`. Not built: `AddActivity<T>`, `AddTownTask<T>`, `AddFightTactic<T>`, `AddBossTactic<T>`, `AddInterjection<T>`, `AddMobility<T>` and `AddGoal` (see the note in section 4). Never references Microsoft.Extensions.Hosting. |
| `src/D2Dotnet.Overlay` | net10.0-windows (WinForms) | D2Dotnet.Automation, D2Dotnet.Automation.Windows (`GameWindow`'s projection; stage 68), M.E.DependencyInjection.Abstractions | yes | `LayeredOverlayWindow` (Overlay.cs:161-437, 809-849), `OverlayRenderer`, `IOverlayContributor`s fed by `IAutomationEvents`, typed `CharacterPanelModel` instead of pipe strings. |
| `src/D2Dotnet.Tools` | net10.0-windows | Automation, Automation.Windows | no: run from the repository, `dotnet run --project src/D2Dotnet.Tools` (a .NET tool cannot target net10.0-windows) | The ~60 `D2_*` probes of Program.cs as `IDiagnosticCommand`s: `data`, `map`, `probe`, `re`, `run`. |
| `src/SampleBot` | net10.0-windows Exe | all of the above + Microsoft.Extensions.Hosting | no | The composition root, `BotOptions`, the `GoalHost`, and its choices (`SampleBotServices`: its goal, the gold farming, the Countess runs). |
| `tests/D2Dotnet.Tests` | existing | | | Library tests, plus tests of the facts moved in. `NoRealInputTests` keeps scanning all of `src`. |
| `tests/D2Dotnet.Automation.Tests` | net10.0 (also the Linux CI job) | Automation, Extensions.DependencyInjection | no | Everything that needs no Windows: the roles over `FakeGameState`, `RecordingGameInput`, `FakeQuestBot` and `FakeTimeProvider`, the quests, the goals, the facts' golden tests, `LayeringTests`, `NoSwallowedInterruptsTests`, `OneWaitPrimitiveTests`, `AsyncAllTheWayTests`. It also holds the golden files and the recorded moments of all three projects (`Golden/`). |
| `tests/D2Dotnet.Automation.Windows.Tests` | net10.0-windows | all the packages, not the SampleBot | no | The golden tests over the whole provider (`GoldenServices`), the class profiles', the input stack and the hook, the overlay, the diagnostic commands. |
| `tests/SampleBot.Tests` | net10.0-windows | the SampleBot | no | The SampleBot's own: its options, host, choices and size, the golden tests of its goal, its composition root resolved whole; and `NoMutableStaticsTests`, as every assembly is beside it. |

New projects sit beside `src/D2Dotnet`, never inside it, so `PackageTests` (which lists `LICENSE-*` under the
library folder) stays valid. `docs/design.md` decision 1 becomes: *"One core library with no dependencies, plus
opt-in automation packages. The repository ships one sample program."*

### 3.2 The layers and their namespaces

```
D2Dotnet.Automation
├── World            L1  IGameState (pure reads), IHeartbeat + IHeartbeatGuard, HeartbeatPlayer, IGameClock, WorldGrid,
│                        ActMapCache (IActMap), IWaypointRegistry, ThreatTracker, TargetBlacklist, MonsterQueries
├── Steps            L2  IGameInput, IUnitTargeter, IUnitClicks, IScreenAim, IInputHook, ISkillCaster, ISkillHotkeys
│   └── Panels           GameUi, InventoryPanel, StashPanel, VendorPanel, WaypointPanel, ImbuePanel, CubePanel,
│                        GoldDialog, NpcDialog (+ INpcDialogOpener), PanelCloser, QuestLogProof
├── Movement         L3  IMobility (WalkMobility, TeleportMobility, BladeWarpMobility, LeapMobility), IMovement,
│                        IStraightWalk, TeleportPlanner, CastTiming
├── Navigation       L3  ITraveler (Traveler + ITravelLeg), IWalker (Walker + WalkSession), IInterjection, IStuckHandler,
│                        WarpTraveler + IWarpObstacleHandler, WaypointTraveler, SeamCrosser, DoorService, LevelExplorer
├── Interaction      L3  ObjectInteractor (IObjectUse), NpcInteractor (INpcTalk), LootCollector + IPickupPolicy,
│                        ShrineUser, Cinematics
├── Combat           L3  FightEngine + IFightTactic (files in Tactics/), IAttackStrategy, ITargetSelector, IPositioning,
│                        IImmunityPolicy, IBuffStrategy, ISummonStrategy, HazardService, BossFighter + IBossTactic,
│                        AreaClearer, SkillMana, SkillKeyBinder
├── Survival         L3  ISurvivalPolicy, SurvivalCheck, PotionDrinker, FieldUpkeep, MercenaryTender, BeltRefiller, Retreat,
│                        DeathRecovery, CorpseRecovery, CorpsePickup
├── Town             L3  TownPortalService, PortalTracker, ShopService, StashService, GoldService, RepairService,
│                        IdentifyService, MercenaryService, RestockService + IRestockPlan, HoradricCube, CubeUpgrades,
│                        TownHealer, TownSeller, GearShopper, BeltStocker, TownTripCheck, TownVisitEnds
├── Items            L3  IItemEvaluator (GearEvaluator), KeepPolicy, SellPolicy, IStashPolicy, RunewordPlanner, RunewordCrafter,
│                        BaseHunter, EquipmentService (+ WieldScope), GearWearer, QuestWeapons, InventoryKeeper, InventoryPacker
├── Session          L3  GameSessionManager (one NewGame path), GameEntrance, GameEntry, IGameLifecycleHandler
├── Build            L3  CharacterBuild, PointSpender
├── Activities       L4  IActivity, ActivityContext, TownRoutine + ITownTask, TownTasks (ITownVisits), LevellingActivity,
│                        CollectWaypointsActivity, RespecActivity, RewardsActivity, ObtainRunewordActivity
├── Quests           L4  QuestActivity (template method), QuestServices, QuestSteps (fluent shapes), QuestCatalog,
│   └── Act1..Act5       one class per quest; act-specific IBossTactics live with their act
├── Farming          L4  BossRun (Countess preset), GoldFarmRun, FundsRequests, FarmingMode
├── Goals            L5  IGoal, PlacedActivity, GoalRunner, QuestRunner, ActivityPreparation, IActivitySelector,
│                        IInterruptHandler, IRequiredLevelPolicy,
│                        Goals.CompleteGame/CompleteDifficulty/CompleteAct/ReachLevel/ObtainRuneword
├── Characters       x   CharacterProfile, SkillTable, CombatStyle, BuildPlan, MercenaryPlan, BeltLayout,
│                        Profiles (8 classes + Generic), ICharacterProfileProvider, CharacterContext
├── Diagnostics      x   IAutomationEvents, IActivityReporter, ActivityLog, InputStats, the GameWatchers (Watchdog,
│   └── Recording        HangProbe, IdleMonitor, ProofTrailWatcher), ProofTrail, SceneDescriber, SpotDescriber; --record
├── Persistence      x   IPersistentStore, StoreKey, JsonFileStore, DataFolder, typed stores
└── GameAgent.cs         the facade (section 4)
```

`LayeringTests` enforces the rule with no exception. Where a lower layer must ask for something a higher one does (a panel
that needs an NPC's dialog opened, the walk that needs a fight), it takes a small role interface of its own layer that the
higher one implements; stage 69 in section 12.2 lists them.

Encounters stay together. The judges objected that one fight (Duriel, Mephisto's moat) was spread over three
namespaces. Generic boss tactics (`PlainBossTactic`, `PortalFirstBossTactic`) live in `Combat`, beside the `BossFighter`; an
encounter-specific tactic (`MephistoMoatTactic`, `CouncilTactic`, `DiabloSealsTactic`, `AncientsTactic`,
`BaalWavesTactic`) lives in its act's quest folder beside the quest that uses it. It implements the L3
`IBossTactic` and registers into L3's chain, so it is a plugin, not an upward call.

## 4. The public API a bot writer sees

> Built so far (stage 69): `AddD2Automation`, `AddCharacterProfile(s)`, `AddWindowsGameInput` (it takes the hook of an
> attached game), the `GameAgent`, the quests and every role interface. A role is replaced by registering one's own before
> `AddD2Automation` (all its registrations are `TryAdd`). Which registration to make depends on the role:
>
> - **By its interface.** Every role interface the library implements is registered (`RoleRegistrationTests` fails on one
>   left out), and reaches every consumer that takes it. The policies and strategies have no other name, so one's own is the
>   only one there is: `ISurvivalPolicy`, `IRestockPlan`, `IStashPolicy`, `IPickupPolicy`, `IImmunityPolicy`,
>   `ITargetSelector`, `IBuffStrategy`, `ISummonStrategy`, `ILevellingPlan`, `IRequiredLevelPolicy`, `IQuestPanels`,
>   `IWalkState`, `IPlayerGrid`, `IHopRest`, `ILevellingQuests` and the stores. So are, though their class is registered too, the ones nobody asks by
>   class: `IAttackStrategy`, `IHurtCheck`, `IMonsterFight`, `IBossFight`, `INearbyFight`, `IMovement`,
>   `ILevellingAreaSelector`, `IActivitySelector`, `IActivityPreparation`, `IObjectUse`, `INpcTalk`, `INpcDialogOpener`,
>   `ITownHealer`, `ITownVisits`, `ITransmuter`, `IWeaponSwap`, `IRewardAnvil`, `IPointSpender`, `ISpotDescriber`,
>   `IQuestLogProof`, `ICountessTargets`, `ISocketBases`, `IImbueBases`, `IActMap`, `ILevelPresets`, `IWalkableGround`, `IGameClock`,
>   `ICarriedItems`, `ICursorClearer`, `IRoomMaker`, `ICorpsePickup`, `IManaTopUp`, `INearbyObjects`, `IObjectReach`,
>   `IWaypointRegistry`, `IWaypointMenu`, `ICinematics`, `IAreaTransitionWaiter`, `ISkillHotkeys`, `ISkillCaster`.
>   (One class under two interfaces, such as the attack's `IAttackStrategy` and `IHurtCheck`, is replaced under both.)
> - **By its interface, in part.** A few services use more of a class than its interface has, and keep the library's own:
>   `IWalker` (not the walk's own `WalkMobility`, `WalkState` and the overlay's route), `ITraveler` (not `WalkState`),
>   `IStraightWalk` (not the `Walker`), `IWaypointActivation` (not the legs that travel by waypoint), `INewGames` (not the
>   run's preparation), `IItemEvaluator` (not what asks of the mercenary's gear, the sets, the bases or the strength aimed
>   at), `INpcMenu` (not the services that buy and sell), `IBeltRefill` (not the town's filling of the belt), `IPackOpener` (not
>   the attack's own Meteor), the pick-up's `INearbyLoot`, `IQuestLoot` and `IPickupReach`, `ITownPortalTrips` and
>   `ITownPortalHere`, `IMercenaryKindCheck`, `IRepairBudget`, `ILevellingProgress`, `ILevelExplorer`, `IFieldUpkeep`,
>   `IGameState` and `IHeartbeat`.
> - **By its concrete type.** To reach those services too, the class itself is registered first (`Walker`, `GearEvaluator`,
>   `ShopService`, `LootCollector`...), made with one's own parts: the interfaces are aliases of that one instance. The
>   services without a role interface (`FieldMode`, `MonsterQueries`, `StashService`, `SellPolicy`...) and the options
>   records have only this way. These classes are sealed, so it changes what they are made with, not what they do.
> - **As a list.** The mobilities (`IReadOnlyList<IMobility>`) and what is done around a new game
>   (`IReadOnlyList<IGameLifecycleHandler>`) are one registration each, replaced whole; an activity joins the goal as a
>   `PlacedActivity`, and the goal is an `IGoal` registration.
> - **Not from outside, yet.** Fixed lists inside the registrations: the walk's chores (`IInterjection`), the ways out of a
>   stall (`IStuckHandler`), the legs of a journey (`ITravelLeg`), what is in the way of a warp (`IWarpObstacleHandler`),
>   the fight tactics (`IFightTactic`), what comes beside an attack (`IAttackTactics`), the boss tactics (`IBossTactic`),
>   the heartbeat's guards (`IHeartbeatGuard`), the interrupt handlers (`IInterruptHandler`) and a visit's tasks
>   (`ITownTask`). Another list means registering the class that holds it (`Walker`, `Traveler`, `WarpTraveler`,
>   `FightEngine`, `SkillTableAttack`, `BossFighter`, `Heartbeat`, `GoalRunner`, `TownRoutine`). `IVisitedTown` is private to `TownTasks`:
>   the visit under way, which nothing but its own routine asks.
>
> The samples below are compiled (`docs/samples`; `DocsTests` holds this section to it). The `Add...<T>` helpers and `AddGoal`
> first planned here were not built: the registrations above do what they were for.

### 4.1 A whole bot for any class

```csharp
using var game = GameInstall.Open(@"C:\Program Files (x86)\Diablo II Resurrected");
using var log = new RunLog(Console.Out);
using var attached = GameAttachment.Attach(new() { InstanceName = "MyBot" }, game.Data,
    new DataFolder(DataFolder.DefaultPath()), log.Activity, log.Loggers);
if (attached is null)
    return 1; // (the console says why: another bot running, no game, no hook)

using var bot = new ServiceCollection()
    .AddRunLog(log).AddD2Dotnet(game).AddAttachedGame(attached)
    .AddSingleton(new ClockOptions { BeatOnWait = true })
    .AddD2Automation().AddCharacterProfiles().AddGameEntrance()
    .BuildServiceProvider();

if (await bot.GetRequiredService<GameEntrance>().EnterAsync(cancellationToken) is null)
    return 1;
bot.GetRequiredService<CurrentGame>().OpenGameScope();
using var safePoints = bot.GetRequiredService<IGameClock>().BeatOn(bot.GetRequiredService<WaitHeartbeat>());
try
{
    await bot.GetRequiredService<QuestRunner>().RunAsync(cancellationToken: cancellationToken);
}
catch (AutomationStoppedException stopped) // (End pressed, or the run gave up: it says why)
{
    Console.WriteLine(stopped.Message);
    return 2;
}
```

([Getting started](getting-started.md) has the `using` lines and what each step does.) A bot that runs in a Generic Host wraps
this in a `BackgroundService`, as the SampleBot's `GoalHost` does (`src/SampleBot/GoalHost.cs`, section 9).

### 4.2 The easy methods: `GameAgent`

`GameAgent` is a facade grouped by noun, so the methods can be found by typing `agent.`. It is resolved from the
game's provider.

```csharp
GameAgent agent = bot.GetRequiredService<GameAgent>();             // (the provider of section 4.1)

await agent.Travel.ToAsync(AreaId.BlackMarsh, ct);                 // waypoint, portal, warps or walking
await agent.Travel.WalkToAsync(MonsterId.Akara, ct);               // an NPC, by who it is
await agent.Npcs.TalkToAsync(MonsterId.Akara, ct);                 // travels to her town if needed
await agent.Combat.ClearAreaAsync(radius: 20, ct);
await agent.Combat.KillAsync(MonsterId.BloodRaven, ct);            // the IBossTactic for this boss and build
await agent.Items.PickUpNearbyAsync(range: 15, ct);
await agent.Town.PortalHomeAsync(ct);
await agent.Town.VisitAsync(TownVisitProfile.Full, ct);            // heal, identify, sell, stash, restock...
await agent.Town.PortalBackAsync(ct);                              // through the portal she came home by
RunewordPlan? plan = agent.Runewords.Best();                       // best makeable for what she owns
await agent.Runewords.ObtainAsync("Insight", forMercenary: true, ct);
await agent.Runewords.ObtainBestAsync(ct);
await agent.Quests.CompleteAsync(QuestId.Act1SistersBurialGrounds, ct);
await agent.Acts.CompleteAsync(ActId.Act2, cancellationToken: ct); // every quest of the act, in order
await agent.Session.NewGameAsync(Difficulty.Nightmare, ct);
MainPlayer me = agent.State.Player;                                // pure read, no side effects
```

Each method is a thin call into an L3 service or an L4 activity, so it uses the same code the goal runner uses.
Every method may throw an `AutomationInterruptedException`. A caller outside a `GoalRunner` gets the same handlers
by calling `agent.RunAsync(activity, ct)`, which runs the interrupt chain (section 7).

### 4.3 Writing a quest

```csharp
/// <summary>Radament killed in the sewers, then Atma told.</summary>
public sealed class RadamentsLairMyWay(QuestServices services) : QuestActivity(services)
{
    public override QuestId Quest => QuestId.Act2RadamentsLair;

    public override IReadOnlyList<MonsterId> RewardGivers => [MonsterId.Atma];

    public override int MinimumLevel(ActivityContext context) => 14;

    protected override Task RunQuestAsync(QuestContext q, CancellationToken cancellationToken) =>
        q.Steps
            .Travel(AreaId.SewersLevel3Act2)
            .KillBoss(MonsterId.Radament, required: true)
            .PickUp()
            .Proof("Radament dead")
            .DeliverTo(MonsterId.Atma, done: () => IsDone(q.Context))
            .RunAsync(cancellationToken);
}
```

The steps of `QuestSteps` replace the three copies of fetch-from-a-container (`FetchQuestItem`, `KhalimPartQuest`,
`Act3.FetchFrom`) and the hand-written visit-every-preset loops. A whole quest of a common shape is a class the library has:

```csharp
/// <summary>The Horadric Cube fetched from its chest in the Halls of the Dead: a shape the library has.</summary>
public sealed class TheCubeMyWay(QuestServices services)
    : FetchQuest(services, QuestId.Act2TheHoradricStaff, AreaId.HallsOfTheDeadLevel3, ObjectId.HoradricCubeChest, ItemId.HoradricCube)
{
    public override bool IsDone(ActivityContext context) => Services.HasItem(ItemId.HoradricCube);
}
```

### 4.4 Injecting a strategy

Everything is registered before `AddD2Automation`, which keeps what is there (a profile after `AddCharacterProfiles`):

```csharp
public static IServiceCollection AddMyChoices(this IServiceCollection services) => services
    .AddSingleton(new SurvivalOptions { HardestBlow = new(Normal: 15, Nightmare: 30, Hell: 40) })   // a policy's numbers
    .AddSingleton<ISurvivalPolicy, CarefulSurvival>()      // a role, by its interface
    .AddMyBossTactics()                                    // a list one class holds: the BossFighter, with yours in it
    .AddMyTownVisits()                                     // the town visits with a task of one's own
    .AddMyQuest()                                          // a PlacedActivity: a quest of one's own in the goal
    .AddD2Automation()                                     // the library's, for what is not registered yet
    .AddCharacterProfiles()
    .AddCharacterProfile(ClassProfiles.BlizzardSorceress); // a build: the last one of a class is the one played
```

A role of one's own takes what it needs in its constructor, the library's default included:

```csharp
/// <summary>The library's survival, and out of a game at half her life whatever it says.</summary>
public sealed class CarefulSurvival(SurvivalOptions options, GameDatabase data) : ISurvivalPolicy
{
    private readonly DefaultSurvivalPolicy _rules = new(options, data);

    public SurvivalDecision Evaluate(SurvivalContext context) => context.Life < 50 && context.Difficulty == Difficulty.Hell
        ? new SurvivalDecision(SurvivalAction.LeaveGame, "half her life gone in Hell")
        : _rules.Evaluate(context);
}
```

## 5. Strategy interfaces

> The blocks of this section are the first sketch, kept for why each role is there. The code and its API reference (the site,
> or the interfaces' own remarks) are what is true now: members changed as the code moved in. The roles sketched here that did
> not become an interface (one implementation each, principle 6) are:
>
> | Sketched | Now |
> |----------|-----|
> | `IBuildStrategy` | `CharacterBuild` (the plan) and `PointSpender`, behind `IPointSpender` |
> | `IMercenaryPolicy` | `MercenaryService`, over the profile's `MercenaryPlan` |
> | `IKeepPolicy` | `KeepPolicy` |
> | `ISellRule` | `SellPolicy` |
> | `IRunewordPlanner` | `RunewordPlanner` |
> | `IRetreatPolicy` | `Retreat` and `RetreatOptions` |
> | `IDeathPolicy` | `DeathRecovery` |
> | `IEngagementPolicy` | the `Walker`: nothing on the way is fought while she has the mana to teleport, else the interjections |
> | `IRewardPolicy` | `RewardsActivity` |
> | `IWorldGrid` | `WorldGrid`, behind `IPlayerGrid` and `IWalkableGround` |

**The wish list.** `IWishList` (`WishList`) is the one answer to "does she want this, and why": it asks the plans there are
(gear, runewords, cube, imbue, restock, former gear) and adds none. Whatever picks up, stashes, swaps, sells, drops, cubes or
buys asks it, and `WantedGuard` stands before the two clicks an item is lost by (the shop's and the ground's), refusing one
that is wanted. A test fails when another file clicks there.

Conventions for every role:

- One context parameter per method (`FightContext`, `MoveContext`, `TownContext`...), so a parameter can be added
  later without breaking implementations. The context exposes `State` (`IGameState`), `Profile`, `Clock` and
  `Events`.
- Async members return `Task`/`ValueTask` and take `CancellationToken cancellationToken = default` last.
  CPU-only decisions (pathing, scoring, choosing) are synchronous.
- Lifetimes: roles are **singletons of the game's provider**. One that reads the profile asks `CurrentGame` for it each time,
  and what one keeps for a game is cleared by an `IGameLifecycleHandler` (section 7.3).
- Several implementations are an `IEnumerable<T>` with an `Order`, or a `CanUse`/`Score` pair. Keyed services are
  used only to look up presets by `CharacterClass`, never with `KeyedService.AnyKey` (it throws on .NET 10).
- Public interfaces are frozen with PublicApiAnalyzers. A shipped interface never gains a member; a new capability
  is a new interface.

### 5.1 L1 World

```csharp
/// <summary>Reads the running game. Pure: no input, no throwing on game events, no screenshots.</summary>
/// <remarks>Caches one snapshot per <see cref="Generation"/>. The generation moves on every input sent and on every
/// clock wait, so a read after a click or a pause is always fresh.</remarks>
public interface IGameState
{
    long Generation { get; }
    GameSnapshot Snapshot { get; }
    MainPlayer Player { get; }
    IReadOnlyList<Monster> Monsters { get; }
    Inventory Inventory { get; }
    IReadOnlyList<GameObject> Objects { get; }
    QuestLog Quests { get; }
    OpenMenus Menus { get; }
    /// <summary>Drops the cache; the next read goes to memory.</summary>
    void Invalidate();
}

/// <summary>The reactions that run at a safe point: today the body of Bot.Player() besides the read.</summary>
public interface IHeartbeat
{
    /// <summary>Runs every guard in order. May throw an <see cref="AutomationInterruptedException"/>.</summary>
    void Beat();
    DateTimeOffset LastBeat { get; }
}

/// <summary>One reaction checked at each heartbeat.</summary>
/// <remarks>Defaults, in today's order: StopKeyGuard (End key, throws AutomationStoppedException),
/// DeathGuard (throws CharacterDiedException), AreaArrivalGuard (publishes AreaEntered),
/// StuckWatchdog (Bot.cs:130-160; gaps over 30 s ignored).</remarks>
public interface IHeartbeatGuard
{
    int Order { get; }
    void Check(HeartbeatContext context);
}

/// <summary>The only way to wait. Each call is measured, logs Idle/Slow lines over 200 ms with its reason,
/// observes cancellation and (with ClockOptions.BeatOnWait, stage 23) is a safe point that beats the heartbeat
/// given to its thread by BeatOn.</summary>
public interface IGameClock
{
    TimeProvider Time { get; }
    /// <summary>Synchronous wait for code moved verbatim; token-aware (waits on the token's handle).</summary>
    void Sleep(TimeSpan duration, string why);
    ValueTask DelayAsync(TimeSpan duration, string why, CancellationToken cancellationToken = default);
    /// <summary>Polls each new generation until <paramref name="done"/> holds; false on timeout.</summary>
    ValueTask<bool> UntilAsync(Func<IGameState, bool> done, TimeSpan timeout, string why,
        CancellationToken cancellationToken = default);
    /// <summary>The calling thread's waits beat <paramref name="heartbeat"/> until the scope is disposed.</summary>
    IDisposable BeatOn(IHeartbeat heartbeat);
}
```

Also in L1, as concrete classes: `IWorldGrid` (live collision over the generated grid; `GridHere`,
`OverlayLiveCollision`), `ActMapCache` keyed by (seed, difficulty, act), `IWaypointRegistry`, `ThreatTracker`
(`MonsterToFight`/`Oncoming`), `TargetBlacklist`, `MonsterQueries` (`Enemies`, `DrainsMana`, `GivesExperience`,
`IsImmune`, `IsDeadly`, `IsSummoner`).

**What monsters are to her** has one home: `IThreatAssessment` (the interface here, the default `ThreatAssessment` in
Combat). It grades the monsters round a spot, or an area's before she goes there (`AssessArea`: its packs, and apart from them the worst that stands
there for certain, `CertainMonsters`, with its guards and curses): harmless, nuisance,
danger, deadly, with the reason in a player's words, by the share of *her* life they take in the time she means to be
there (`ThreatStay`: passing, working, resting, fighting): their blows, hit chance, elements and reach from the game's
tables (`MonsterStrength`, by difficulty and area level, with the champion and unique bonuses) against her defence,
block, resistances, absorb and potions. The same pack is deadly at level 12 and nothing at 65, by the same numbers.

### 5.2 L2 Steps

```csharp
/// <summary>Window-message input to the game. Never the real mouse or keyboard.</summary>
public interface IGameInput
{
    void AimAt(ScreenPoint point);
    void LeftClick();  void RightClick();  void ShiftLeftClick();  void RightClickStandingStill();
    void PressKey(VirtualKey key);  void ShiftPressKey(VirtualKey key);
    void TypeText(string text);
}

/// <summary>Clicks a unit by writing it in as the game's hovered unit while the click goes.</summary>
public interface IUnitTargeter
{
    Task<bool> InteractAsync(UnitRef unit, MouseButton button = MouseButton.Left, ClickAim? aim = null,
        CancellationToken cancellationToken = default);
    /// <summary>Holds the hover on a unit for a burst of casts; dispose to release.</summary>
    IDisposable Hold(UnitRef unit);
}

/// <summary>The in-game hook: answers the game's cursor and Shift reads, blocks its own cursor and focus calls.</summary>
public interface IInputHook
{
    void Aim(ScreenPoint point);
    void Shift(bool down);
    BlockedCalls Blocked { get; }
}

/// <summary>Selecting and casting skills.</summary>
public interface ISkillCaster
{
    bool CanCast(SkillId skill, ManaReserve reserve = default);
    int ManaCostOf(SkillId skill);
    Task<bool> SelectRightAsync(SkillId skill, CancellationToken cancellationToken = default);
    Task<bool> CastAtAsync(SkillId skill, Point world, CancellationToken cancellationToken = default);
    Task<bool> CastAtUnitAsync(SkillId skill, UnitRef unit, CancellationToken cancellationToken = default);
    Task<bool> CastAtSelfAsync(SkillId skill, CancellationToken cancellationToken = default);
}

/// <summary>Binds skills to hotkeys by writing the game's binding table.</summary>
/// <remarks>The skills come from one place, <see cref="CharacterProfile.SkillsToBind"/> plus each usable
/// IMobility's RequiredSkills plus Tome of Town Portal. That replaces Bot.cs:70, Quests.cs:916 and Program.cs:1746.</remarks>
public interface ISkillHotkeys
{
    Task EnsureBoundAsync(IEnumerable<SkillId> skills, CancellationToken cancellationToken = default);
    Task SetLeftSkillAsync(SkillId skill, CancellationToken cancellationToken = default);
}
```

The panels are sealed classes, not interfaces (principle 6). Their layout comes from `HdLayout`/`StashLayout`,
built from the install in DI.

### 5.3 Class roles (L3, composed from the profile)

```csharp
/// <summary>The profile of the character being played. Resolved once per game scope, after the class is read.</summary>
public interface ICharacterProfileProvider
{
    /// <summary>The profile registered for the player's class (and chosen build), else GenericProfile.</summary>
    CharacterProfile For(MainPlayer player);
}

/// <summary>How she damages one target (today's ICombat, minus MeteorAt and the Bot parameter).</summary>
/// <remarks>Default SkillTableAttack: reads Profile.Skills (pre-attack, boss, others, immune fallback,
/// low-mana fallback, per-monster overrides), checks live per-unit resistances and mana, and attacks through
/// CastBurst (ranged: 40 ms spacing, 50 ms settle, hover held for the burst) or MeleeSwing (walks into reach,
/// hover held). Sorceress: decorated by SorceressMeteorTactics.</remarks>
public interface IAttackStrategy
{
    IReadOnlyList<SkillId> RequiredSkills { get; }
    AttackChoice? Choose(FightContext context, Monster target);
    bool CanHurt(FightContext context, Monster target);
    bool StopsAtFirstHit(FightContext context);
    Task<AttackResult> AttackAsync(FightContext context, AttackChoice choice, CancellationToken cancellationToken = default);
}

/// <summary>Optional: open on a pack at a spot before she lands there (today ICombat.MeteorAt).</summary>
/// <remarks>Default NoPackOpener. Sorceress: Meteor (Bot.cs:1369-1397). Others may register Blizzard, Hammers.</remarks>
public interface IPackOpener
{
    Task<bool> OpenOnPackAsync(FightContext context, Point at, CancellationToken cancellationToken = default);
}

/// <summary>Which monster to fight next. Default: summoners first, then the one pressing her, then the nearest
/// with a shot (FightNearby 2113-2158, 2622-2631).</summary>
public interface ITargetSelector
{
    Monster? Next(FightContext context, IReadOnlyList<Monster> candidates);
}

/// <summary>Where to stand to hit a target. RangedPositioning (WayToClearShot, the missile line, Profile.Style.CastRange)
/// or MeleePositioning (reach and reachability), chosen by Profile.Style.</summary>
public interface IPositioning
{
    bool HasShot(FightContext context, Monster target);
    Point? SpotToAttackFrom(FightContext context, Monster target);
}

/// <summary>What to do with a monster she cannot hurt, in order: secondary skill, a curse that breaks the
/// immunity (Lower Resist / Amplify Damage when it brings the resistance under 100), the mercenary, skip when not
/// required, new game when a required boss is immune to everything the build has.</summary>
public interface IImmunityPolicy
{
    ImmunityPlan Plan(FightContext context, Monster target);
}

// (What is built beside it, 2026-12-14: whom only part of her attacks hurts. The profile's LifeShare skill (Static Field) is
// the ShareOfLifeCast tactic's, after Kite and before the one at arm's length, and the MercenaryBossFight's; a table with
// HitsPerCast is a build of two elements, whose attack at a target is the one that does most to it; IHurtShare tells how
// much a monster resists, by which a level only crossed (FieldMode.Passing) is crossed past what she hardly hurts.)

/// <summary>A way to move. Several are registered; the highest score that can be used wins, per hop.</summary>
/// <remarks>WalkMobility always (FollowPath: 4/2 tolerance, 400 ms stall, 2-subtile interrupt). TeleportMobility
/// whenever she has Teleport from any source (class skill, Enigma, charges), read from memory, with the mana reserve
/// from Profile.MobilityManaReserve and cast time from CastTiming (FCR breakpoints) instead of CastMs = 550.
/// BladeWarpMobility for a Warlock with Blade Warp.</remarks>
public interface IMobility
{
    MobilityKind Kind { get; }                       // Walk, Blink, Dash
    IReadOnlyList<SkillId> RequiredSkills { get; }
    bool CanCrossHiddenWalls { get; }
    bool CanUse(MoveContext context);
    double Score(MoveContext context, Point to);
    IReadOnlyList<Point>? Plan(MoveContext context, Point to);
    Task<MoveResult> StepAsync(MoveContext context, IReadOnlyList<Point> plan, CancellationToken cancellationToken = default);
}

/// <summary>Move to a spot with the best usable mobility; replaces the 7+ copies of "teleport, else walk"
/// (Bot.cs and QuestsAct3.cs:236-243). Escape(point) is the dodge form: blink if possible, else walk.</summary>
public interface IMovement
{
    bool Can(MobilityKind kind);
    Task<bool> MoveToAsync(Point to, CancellationToken cancellationToken = default);
    Task<bool> EscapeAsync(Point to, CancellationToken cancellationToken = default);
}

/// <summary>One rule of the fight loop. FightEngine runs the chain in Order each tick; the first that handles the
/// tick ends it. The chain ends with IAttackStrategy.</summary>
/// <remarks>Defaults, in Bot.Fight's exact order (2396-2898): LightningDodge, FireStep, CurseEvasion (needs Blink),
/// SummonerPriority, BossKite, DiabloBeamDodge, AvoidRetaliation (ranged), PressingAttacker, DoorOnLine,
/// LineOfSight (ranged), Approach (Profile.Style.AttackRange), Kite (UsesMana), ClearLine (StopsAtFirstHit),
/// NoDamageReposition, CasterMeleeGiveUp (only profiles whose melee is a fallback).</remarks>
public interface IFightTactic
{
    int Order { get; }
    bool AppliesTo(CharacterProfile profile);
    ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default);
}

/// <summary>How to fight one boss. Several per boss; the highest Priority whose CanUse holds wins.</summary>
/// <remarks>PlainBossTactic for every boss (Boss.Fight, Quests.cs:1087-1151: 0% life beyond 25 is not dead).
/// PortalFirstBossTactic (Duriel, the Council). Act-local: MephistoMoatTactic (needs Blink), CouncilTactic,
/// DiabloSealsTactic, AncientsTactic (never leave the area), BaalWavesTactic.</remarks>
public interface IBossTactic
{
    int Priority { get; }
    bool CanUse(BossContext context);          // context.Boss, context.Profile, context.Movement
    Task<FightOutcome> FightAsync(BossContext context, CancellationToken cancellationToken = default);
}

/// <summary>Keeps the profile's buffs up (Frozen Armor, Holy Shield, Bone Armor, Battle Orders/Command, Burst of
/// Speed, Cyclone Armor) by watching their StateId. New: nothing casts buffs today.</summary>
public interface IBuffStrategy
{
    Task KeepUpAsync(BuffMoment moment, CancellationToken cancellationToken = default);  // Arrival, BeforeBoss, Lapsed
}

/// <summary>Keeps the profile's summons up and recognises them (Necromancer, Druid, Warlock demons).</summary>
public interface ISummonStrategy
{
    Task MaintainAsync(CancellationToken cancellationToken = default);
    bool IsOwn(Monster monster);
}

/// <summary>Where unspent points go, and when to respec.</summary>
/// <remarks>Default PlanBuild: the CharacterBuild.cs engine (prerequisites to depth 5, Strength only while base
/// Str &lt;= base Vit) reading Profile.Build, with save points and phases; GearStrengthGoal pulls Strength for gear
/// out of ItemRules.IsUpgrade.</remarks>
public interface IBuildStrategy
{
    StatId? NextStat(BuildContext context);
    SkillId? NextSkill(BuildContext context);
    bool WantsRespec(BuildContext context);
}

/// <summary>Which mercenary to hire and keep. Default reads Profile.Mercenary (replaces KindFor, TownChores.cs:1199).</summary>
public interface IMercenaryPolicy
{
    MercenaryChoice Choose(MercenaryContext context);
    bool MaySwap(MercenaryContext context);        // never swap a geared mercenary
}
```

### 5.4 Item, town and survival policies (L3)

```csharp
/// <summary>How good an item is for her or her mercenary in a slot (GearValue + ItemRules.Score/Gain).</summary>
/// <remarks>Needs come from the profile: the element of each skill tree from SkillTraits, the caster flag from
/// Profile.UsesMana. That replaces Fire-only (ItemRules.cs:113-115) and the 7 disagreeing caster predicates.</remarks>
public interface IItemEvaluator
{
    double? Score(Item item, EquipTarget who);
    double GainOf(Item item, EquipTarget who);
    bool IsUpgrade(Item item, EquipTarget who);
}

/// <summary>Pick it up off the ground? Pure: today's IsWanted (Bot.cs:3588-3662) without its side effect.
/// NeedsRoom is returned, and the town-trip check decides on the selling trip.</summary>
public interface IPickupPolicy { PickupDecision Decide(Item ground, PickupContext context); }

/// <summary>Keep an item once seen (or identified)? Default from ItemRules.IsKept. A NIP-file policy is planned.</summary>
public interface IKeepPolicy { KeepDecision Decide(Item item, KeepContext context); }

/// <summary>One rule for selling (SurplusPotions, LooseScrolls, Clutter, UnwearableRunewordBase...). All apply.</summary>
public interface ISellRule { bool ShouldSell(Item item, TownContext context, out string reason); }

/// <summary>What goes in the stash and what it replaces (StashPanel.StoreTreasures, Worth, the Tir/Ral rule).</summary>
public interface IStashPolicy { StashDecision Decide(Item item, TownContext context); }

/// <summary>Runewords: the best for a base, the ones worth hunting a base for (Runewords.cs:139-216, pure).</summary>
public interface IRunewordPlanner
{
    RunewordPlan? BestFor(Item @base, RunewordContext context);
    IReadOnlyList<RunewordPlan> Wanted(RunewordContext context);
    bool IsWorthyBase(Item item, RunewordContext context);
}

/// <summary>One step of a town visit. TownRoutine runs the applicable ones in Order.</summary>
/// <remarks>Defaults, in TownChores.Run's order (75-187): Heal, Identify, Sell, Stash, Restock, Repair (before
/// spending, and again after), ReviveOrHireMercenary, GearMercenary, WearUpgrades, CubeUpgrades, MakeRunewords,
/// SpendPoints, BindSkills, ReadBooks, CollectRewards, KeepFreeBlock, HuntBases (every 30 min), StashGold last.
/// TownVisitProfile Full, Quick (40-73) and Selling (253-270) pick the subset.</remarks>
public interface ITownTask
{
    string Name { get; }
    int Order { get; }
    bool ShouldRun(TownContext context, out string reason);
    Task<TownTaskResult> RunAsync(TownContext context, CancellationToken cancellationToken = default);
}

/// <summary>What to buy: potions, scrolls, keys, antidotes and thawings before a boss that needs them.</summary>
/// <remarks>Default from Shop.BuyPotions/Scrolls/Keys (243-512); belt and spares from Profile.Belt and UsesMana.</remarks>
public interface IRestockPlan { IEnumerable<RestockLine> Lines(TownContext context); }

/// <summary>The survival decision at a check: what to drink, and when to leave.</summary>
/// <remarks>Decisions: Continue, DrinkRejuvenation, DrinkHealing, DrinkMana, DrinkAntidote, DrinkThawing,
/// WaitForMana, Retreat(reason), LeaveGame(reason). The default: two potion controllers (below); its numbers in
/// SurvivalOptions.</remarks>
public interface ISurvivalPolicy { SurvivalDecision Evaluate(SurvivalContext context); }

/// <summary>What a retreat does (Retreat 4539-4581): portal or walk, and whether the area is now avoided.</summary>
/// <remarks>Default: the second retreat within 3 min avoids the area for 10 min, never a town or a hit-and-run lair.</remarks>
public interface IRetreatPolicy
{
    RetreatPlan Plan(RetreatContext context);
    bool IsAvoided(AreaId area);
}

/// <summary>After a death: new game then corpse (default, offline), or walk back to the corpse.</summary>
public interface IDeathPolicy { DeathRecoveryPlan Plan(DeathContext context); }

/// <summary>Fight this monster on the way, or pass it? Default: Bot.cs:315-322 and 1285-1288; with a usable Blink
/// nothing on the way is fought, a pack where a hop lands gets IPackOpener first.</summary>
public interface IEngagementPolicy { bool ShouldFight(Monster monster, MoveContext context); }
```

**The default survival: two potion controllers** (`DefaultSurvivalPolicy`, since 2026-12-14; before, a tree of fixed life
levels). Four parts, each tested alone:

- `PidController`: pure, driven by the samples' own times. P asks for what is missing to the wanted level, D (on the
  filtered measurement) for as much as is being lost, I for more when a loss goes on; the integral stops at saturation.
- `PotionEffects` and `PotionsAtWork`: what each potion gives each class (misc.txt, charstats.txt), and what the ones drunk
  still give. Rates do not add up (amounts and times do), so a second potion of the same strength heals longer, not faster:
  only a stronger one, or a rejuvenation, answers a greater loss.
- `VitalController`: follows the readings of the last 10 seconds (`VitalsHistory`, forgotten at an area load) and the potions
  drunk through the PID, in points: what she loses a second, the worst second of late, and what she needs. It starts anew at
  each check from what is kept, so a decision is a pure function of its context.
- `DefaultSurvivalPolicy`: the weakest potion of the belt that gives what is needed, the strongest when none does, and none
  that would run over; a rejuvenation when no potion over time acts before danger. She leaves when her life, projected over
  the time the way out takes (the portal 2.5 s, the menu 0.8 s) with the best she can drink, would not outlast one blow more:
  to town while there is the time for it, else out of the game. An empty belt is the same case: nothing she can drink heals.

Healing, mana and rejuvenation potions are drunk from the belt alone; antidotes and thawing potions are carried. Want of
mana never makes her leave. `SurvivalSimulationTests` runs the controllers and the levels before them over recorded fights.

### 5.5 Navigation (L3)

```csharp
/// <summary>A side errand at a safe point of a walk or fight, run to completion and never nested.</summary>
/// <remarks>Defaults by Priority: OncomingThreat (fought before anything else, the River of Flame fix), Loot
/// (quest items first, never given up), ShrineAndChest (900 ms chest wait), BeltRefill (when quiet), Buffs.
/// "Never nested" replaces the _usingObject and _openingDoor re-entrancy flags.</remarks>
public interface IInterjection
{
    int Priority { get; }
    bool Wants(InterjectionContext context);
    Task RunAsync(InterjectionContext context, CancellationToken cancellationToken = default);
}

/// <summary>One way out of a stall, tried in Order: DoorHandler, HiddenWallHandler (only with a mobility that
/// CanCrossHiddenWalls), MercenaryInWayHandler (keeps its 800 ms on purpose), SidestepHandler, GiveUpHandler (Stuck).</summary>
public interface IStuckHandler
{
    int Order { get; }
    Task<StuckResolution> TryAsync(StuckContext context, CancellationToken cancellationToken = default);
}

/// <summary>One kind of leg between areas, tried in Travel's precedence (Bot.cs:343-485): CrossAct, SpecialEntrance
/// (Arcane Sanctuary, Tristram, Canyon), ActivatePassingWaypoint, TownPortalHome, PortalBack, WaypointShortcut,
/// Route (warps and seams), then fallbacks (red portal, portal home, waypoint home, new game once).</summary>
public interface ITravelLeg
{
    int Order { get; }
    bool TryPlan(TravelState state, [NotNullWhen(true)] out TravelStep? step);
}

/// <summary>Something in the way of taking a warp: Lever, Cover, StandingOnWarp, PortalOverWarp.</summary>
public interface IWarpObstacleHandler
{
    bool Applies(WarpContext context);
    Task<bool> ClearAsync(WarpContext context, CancellationToken cancellationToken = default);
}
```

### 5.6 Activities and goals (L4, L5)

```csharp
/// <summary>A unit of work the goal runner can choose: a quest, a town routine, levelling, a farm run.</summary>
public interface IActivity
{
    string Title { get; }                                   // "Sisters' Burial Grounds", as a player says it
    bool IsDone(ActivityContext context);
    Readiness Readiness(ActivityContext context);           // Ready, NotYet(reason), Blocked(reason)
    int MinimumLevel(ActivityContext context);
    IReadOnlyList<MonsterId> RewardGivers { get; }
    Task<ActivityOutcome> RunAsync(ActivityContext context, CancellationToken cancellationToken = default);
}

/// <summary>A desired end state that lists the activities that lead to it, in priority order.</summary>
public interface IGoal
{
    string Name { get; }
    bool IsAchieved(ActivityContext context);
    IEnumerable<IActivity> Candidates(ActivityContext context);
}

/// <summary>Picks the next activity, with a reason. Default PriorityActivitySelector: the first candidate not done
/// and ready, levelling first when below IRequiredLevelPolicy, gold farming first while IFundsRequests has an open
/// request: exactly QuestRunner.Next/NextAlive (Quests.cs:801-834).</summary>
public interface IActivitySelector
{
    ActivityChoice? Next(IReadOnlyList<IActivity> candidates, ActivityContext context);   // Activity + Reason
}

/// <summary>Recovers from one kind of interrupt. The chain is QuestRunner.Run's catch ladder (Quests.cs:943-1060)
/// in order: Died, Stopped, LowLife (Retreat + heal + QuickReturn), NeedTown (town trip, retry the same activity),
/// TooDangerous (leave the area), Stuck (clear walk blocks; new game on the third in a row), Unexpected (5 per 10 min).</summary>
public interface IInterruptHandler
{
    bool CanHandle(AutomationInterruptedException interrupt);
    Task<InterruptResolution> HandleAsync(AutomationInterruptedException interrupt, ActivityContext context,
        CancellationToken cancellationToken = default);     // Resume, Reselect, NewGame, Stop(exitCode)
}

/// <summary>The level an activity needs now. Default EscalatingLevelPolicy (CountHardTry every 3rd hard try or 2nd
/// beating, the 60 s debounce, the 2% boss-progress rule; Quests.cs:569-799) over GuideLevellingPlan (LevellingGuide.cs).</summary>
public interface IRequiredLevelPolicy
{
    int RequiredLevel(IActivity activity, ActivityContext context);
    void Record(IActivity activity, TryOutcome outcome);
}

/// <summary>Where to level for a target level (GuideAreas, monster-level fallback from the XP formula,
/// too-hard memory, EasierElsewhere; Quests.cs:485-599).</summary>
public interface ILevellingAreaSelector
{
    IReadOnlyList<AreaId> Choose(ActivityContext context, int targetLevel);
}

/// <summary>When to spend Imbue, Socket and Respec rewards. Default follows Maxroll.</summary>
public interface IRewardPolicy { RewardUse? Next(ActivityContext context); }

/// <summary>A blackboard for "I need gold before this": replaces the deliberate double IsDone in QuestRunner.Next
/// (the 38,000-gold Izual case). GoldFarmRun reads it.</summary>
public interface IFundsRequests
{
    void Request(int gold, string forWhat);
    FundsRequest? Open { get; }
    void Satisfied();
}
```

### 5.7 Cross-cutting

```csharp
public interface IAutomationEvents
{
    void Publish<TEvent>(TEvent e) where TEvent : AutomationEvent;
    IDisposable Subscribe<TEvent>(Action<TEvent> handler) where TEvent : AutomationEvent;
}

/// <summary>What she is doing and why, for the panel, the watchdog and the log (replaces the static
/// Bot.Step/Why/Reasons/Where/_lastLog, Bot.cs:4771-4861). Thread-safe.</summary>
public interface IActivityReporter
{
    string Step { get; set; }
    string Where { get; set; }
    IDisposable Because(string reason);
    IReadOnlyList<string> Reasons { get; }
}

/// <summary>One keyed store under %LOCALAPPDATA%\D2Dotnet, replacing about 12 ad hoc files.</summary>
/// <remarks>Scopes: Process, Character, CharacterDifficulty. Existing files keep their paths and formats through
/// adapters, so no learned data is lost. Typed facades: IWaypointStore, ICorpseStore, ISocketCountStore,
/// ILearnedClickStore (ClickTargets.Learned + Shop.TradeHeights), IGameOffsetsStore.</remarks>
public interface IPersistentStore
{
    T? Get<T>(StoreKey key);
    void Set<T>(StoreKey key, T value);
}
```

### 5.8 Options records, not interfaces

Per principle 6 these start as options with today's values. One becomes an interface only when a second
implementation appears.

| Options | Today's source |
|---------|----------------|
| `SurvivalOptions` | the potion controllers of life and mana, how long each way out takes, and what monsters may do before they did it (the hardest blow by difficulty, a boss's, the curse and hemmed-in margins) |
| `RetreatOptions` | HitAndRunAreas (Travincal, Durance 3...), avoid window 3/10 min, QuickReturn |
| `ArrivalOptions` | the ambush rule on returning through a portal (5+ monsters or a boss, 4x250 ms re-reads) and ClearOfPortalArrival |
| `TeleportOptions` | reach 40/34 measured, bad landings, 10 s no-path cache |
| `StuckWatchdogOptions` | box, limit, the 30 s gap rule |
| `ClockOptions` | whether a clock wait beats the heartbeat (off in the library, on in the SampleBot since stage 23), at most every 100 ms |
| `ProofTrailOptions` | every 3 s, key moments, 2 days, 1 GB |

The numbers of the kite, the retaliation, the gold, the repairs, the shops and the trips to town have no record: they are
constants beside their rule (`Kite`, `AvoidRetaliation`, `GoldService`, `RepairService`, `GearShopper`, `TownTripCheck`), until
someone needs another value.

### 5.9 Defaults per class

| Role | Sorceress | Paladin | Necromancer | Amazon | Barbarian | Druid | Assassin | Warlock |
|------|-----------|---------|-------------|--------|-----------|-------|----------|---------|
| `IAttackStrategy` | SkillTableAttack + **SorceressMeteorTactics** | SkillTableAttack (melee swing, then Hammers cast near the target) | SkillTableAttack + CorpseExplosionFollowUp | SkillTableAttack | SkillTableAttack (melee, War Cry) | SkillTableAttack | SkillTableAttack + **TrapPlacement** (5 sentries at one spot) | SkillTableAttack |
| `IPositioning` | Ranged | Melee, then **HammerPositioning** after respec | Ranged | Ranged | Melee | Ranged | Ranged (trap spot) | Ranged |
| `IPackOpener` | Meteor | none, later Hammers | none | none | none | none | none | none |
| `IMobility` extra | Teleport | Charge | (Teleport by charges) | none | Leap | none | Burst of Speed buff | **Blade Warp** |
| `IBuffStrategy` | Frozen Armor | Holy Shield | Bone Armor | none | Battle Orders, Battle Command, Shout | Cyclone Armor | Burst of Speed | none |
| `ISummonStrategy` | none | none | Clay Golem | none | none | (Grizzly) | none | the best of Goatman, Tainted, Defiler (one: they share a place) |
| `IImmunityPolicy` | mercenary (and `LifeShare`: Static Field beside him); two elements after Hell's reset, when allowed | mercenary, skip | Corpse Explosion (magic immunes), Amplify | Lower Resist wand, mercenary | Amplify by wand, mercenary | Hurricane (physical immunes) | Death Sentry, Lower Resist | Sigils, skip magic immunes |
| Survival overrides | defaults | melee | defaults | defaults | melee | defaults | defaults | defaults |

Every class uses `ProfileBuffs`, `ProfileSummons`, `PlanBuild`, `ProfileMercenary`, `GearEvaluator` and
`ProfileRestockPlan`; the column says what the profile data makes them do.

## 6. Any character class

### 6.1 The profile

```csharp
namespace D2Dotnet.Automation.Characters;

/// <summary>A build as data. The default roles read it; only unusual mechanics need code.</summary>
public sealed record CharacterProfile
{
    public required CharacterClass Class { get; init; }
    public required string Build { get; init; }                     // "Fire Sorceress", "Hammerdin"
    public required CombatStyle Style { get; init; }
    public required SkillTable Skills { get; init; }
    public required BuildPlan Plan { get; init; }
    public IReadOnlyList<BuffSpec> Buffs { get; init; } = [];
    public IReadOnlyList<SummonSpec> Summons { get; init; } = [];
    public required MercenaryPlan Mercenary { get; init; }
    public required BeltLayout Belt { get; init; }
    public GearWeights Gear { get; init; } = GearWeights.Default;
    public bool UsesMana { get; init; }                             // the one caster flag (replaces 7 predicates)
    public int MobilityManaReserve { get; init; }                   // replaces FireBall+Meteor at Bot.cs:2958
    public SurvivalOptions? Survival { get; init; }                 // null: library defaults
    public ImmunityFallback Immunity { get; init; } = ImmunityFallback.Default;
    public IEnumerable<SkillId> SkillsToBind() => Skills.All.Concat(Buffs.Select(b => b.Skill)).Concat(Summons.Select(s => s.Skill));
}

public sealed record CombatStyle(CombatKind Kind, int AttackRange, int CastRange, double MissileHalfWidth,
    bool MeleeIsFallback = false);                                  // Kind: Ranged, Melee, Summoner, Trapper, Stationary

/// <summary>kolbot's AttackSkill slots.</summary>
public sealed record SkillTable(
    SkillId? PreAttack, SkillId BossPrimary, SkillId OthersPrimary, SkillId? ImmuneSecondary, SkillId? LowManaFallback,
    IReadOnlyDictionary<MonsterId, SkillId>? PerMonster = null, IReadOnlyList<SkillPhase>? ByLevel = null);

/// <summary>Points as phases. Entries are triggered by a level, or by a quest reward (Den of Evil, Radament, Izual,
/// per difficulty) or Lam Esen; a skill entry may be "save" so two skills arrive together.</summary>
public sealed record BuildPlan(
    IReadOnlyList<BuildPhase> Before, RespecTrigger? Respec, IReadOnlyList<BuildPhase> After,
    StatRule Stats, IReadOnlyList<SkillId> MaxOrder);

public sealed record RespecTrigger(int Level, Difficulty Difficulty, QuestId? Before = null, QuestId? After = null);
public sealed record MercenaryPlan(MercenaryKind Normal, MercenaryKind Nightmare, MercenaryKind Hell, AreaId HireIn);
public sealed record BeltLayout(int HealingColumns, int ManaColumns, int RejuvenationColumns);
```

`GenericProfile` needs no table: right-skill attack, `Melee` style at range 3, stats to Strength for gear and the
rest Vitality, walking only, an Act 2 Might mercenary. Any class, including one added by a future patch, plays with
it.

### 6.2 Builds for all eight classes (data, from Maxroll S16)

`Profiles.FireSorceress` is **today's build**, not a new one. Its tables are copied from
`CharacterBuild.ByClass[Sorceress]` + `SorceressStrength` (CharacterBuild.cs:15-56) and from Combat.cs's
`AttackSkills` (43-50). `SorceressProfileTests` assert that the profile gives the same skill choice, point and belt
decisions as the old tables over the recorded snapshots. The others ship marked `[Preview]` until a live run
proves them (migration stages 44-50).

| Class (build) | Levelling skills | Respec | After respec | Stats | Attack table (boss / others / immune) | Buffs, summons | Mercenary |
|---|---|---|---|---|---|---|---|
| Sorceress (`FireSorceress`, today) | as CharacterBuild.cs today | Energy<=45 rule as a trigger | as today | as today (SorceressStrength) | Fire Ball / Fire Ball, Meteor / mercenary; Static Field at bosses in its reach and packs that resist | Frozen Armor | today's KindFor: Holy Freeze NM/Hell |
| Sorceress (`OrbFireSorceress`, only when registered: `--hell-respec`) | as `FireSorceress` | Hell's Den of Evil | Static Field 6, Frozen Orb 20, Fire Ball 20, Cold Mastery 10, Fire Bolt | as `FireSorceress` | of Frozen Orb and Fire Ball the one that does more to the target (`SkillTable.HitsPerCast`, `AttackWorth`) | Frozen Armor | as `FireSorceress` |
| Sorceress (`BlizzardSorceress`) | Charged Bolt 2-4, Frost Nova + Static Field 6, Nova 12-26, Teleport 18 | 26, before Nightmare | Static 5, Tele 1, Frozen Armor 1, Ice Blast 7, Glacial Spike 9, Blizzard; Cold Mastery; Meteor from 51 | Vit; Str 11-13 and 17-21 (22) | Static Field + Glacial Spike / Blizzard / Meteor | Frozen Armor | A2 on reaching Act 4, Holy Freeze NM/Hell |
| Paladin (`Hammerdin`) | Might 2, Sacrifice 3, Holy Fire 6-9, Zeal + Charge 12 | 19 in Normal, before Mephisto | Blessed Hammer, Concentration, Blessed Aim, Vigor; synergies ~12 above Concentration | Energy 12-13; 18 Str at respec; Str for Spirit, rest Vit | Hammer / Hammer / mercenary (magic damage) | Holy Shield; auras Holy Fire then Concentration | A2 Might |
| Necromancer (`BoneNecro`) | Teeth 2-10, Clay Golem 6, Amplify 11, Iron Maiden 12, Bone Armor 14, Bone Spear 18, Corpse Explosion | 26, Nightmare entry | Corpse Explosion 10, Bone Spear 9, Bone Prison 3; max Spear, Prison, Wall, Teeth | Energy 2-3; Str 12-13 and 17-21 (22) | Bone Spear (+Bone Prison) / Bone Spear then Corpse Explosion / Corpse Explosion | Bone Armor; Clay Golem | A2 Holy Freeze NM/Hell |
| Amazon (`Javazon`) | Fire Arrow 2-5, Poison Javelin 6-10, Exploding Arrow 12-31 | 38, Act 4 Nightmare | Lightning Fury 9, Charged Strike 19, Pierce 5, Dodge/Avoid/Evade | Dex for 50% block, Str for gear, rest Vit | Charged Strike / Lightning Fury / Lower Resist wand, mercenary | none | A2 Pike from Halbu, Might |
| Barbarian (`WarCryBarb`) | Bash 2, Double Swing + Leap 6, Frenzy + Battle Orders 24, War Cry 30 | 31, Normal Cow Level | War Cry to 20, Battle Cry 9, Battle Orders 8, Battle Command 1 | 13 Str, 40 Dex at respec; 10 Dex over 32-40; then 50% block | War Cry / War Cry / mercenary | Battle Orders, Battle Command, Shout | **A1 Fire Rogue** |
| Druid (`WindDruid`) | Firestorm 1-5, Molten Boulder 6-7, Fissure 12-26, Volcano 38 | ~38, Act 2 Nightmare | Tornado 15, Hurricane 9, Cyclone Armor 14 | Str 12-13, 22-26; Str for gear, rest Vit | Tornado / Tornado + Hurricane / skip physical+cold immunes | Cyclone Armor; Grizzly optional | A2 Pike, Might |
| Assassin (`Trapsin`) | Fire Blast 2-5, Burst of Speed 6-11, Wake of Fire 12-31 | 38 | Lightning Sentry 15, Death Sentry 9, Charged Bolt Sentry 10, Cloak, Mind Blast | Energy 2-3; Str 22-26 up to 48 (Spirit) | Lightning Sentry x5 / same + Death Sentry on corpses / Lower Resist | Burst of Speed | A2 Pike |
| Warlock (`AbyssWarlock`) | Miasma Bolt 2-11, Miasma Chains 12-15, Levitate 16, Blade Warp 18, Abyss 30 | 40, after all Nightmare quests | 1 each in the summons and sigils; Abyss 10, Miasma Chains 20, Miasma Bolt 3; Sigil: Death 63-69 | 48 Str, 35 Dex base at respec, rest Vit | Miasma Bolt (boss spam) + Abyss / Miasma Chains / Sigils, skip magic immunes | Goatman, Tainted, Defiler (Consume the Defiler before a boss) | A2 Might |

Every class shares the runeword milestones of the research, which become `BuildPlan` goals: Stealth at 17, Leaf at
19 (Druid, Assassin), Ancient's Pledge, a Staff of Teleportation 20-23 for classes without Teleport, a Wand of Lower
Resistance 30-35 in Nightmare, Spirit and Lore from Nightmare Countess runes, and Insight first on every mercenary.

A Paladin profile written out, to show the shape:

```csharp
public static CharacterProfile Hammerdin { get; } = new()
{
    Class = CharacterClass.Paladin, Build = "Hammerdin",
    Style = new(CombatKind.Melee, AttackRange: 3, CastRange: 3, MissileHalfWidth: 0),
    Skills = new(PreAttack: null, BossPrimary: SkillId.Zeal, OthersPrimary: SkillId.Zeal, ImmuneSecondary: null,
        LowManaFallback: SkillId.AttackSkill,
        ByLevel: [new SkillPhase(FromLevel: 19, Boss: SkillId.BlessedHammer, Others: SkillId.BlessedHammer,
                                 Aura: SkillId.Concentration, Style: CombatKind.Stationary)]),
    Plan = new(
        Before: [Phase.At(2, SkillId.Might), Phase.At(3, SkillId.Sacrifice), Phase.Range(6, 9, SkillId.HolyFire),
                 Phase.At(12, SkillId.Zeal, SkillId.Charge), Phase.Range(13, 19, SkillId.HolyFire)],
        Respec: new(Level: 19, Difficulty.Normal, Before: QuestId.Act3TheGuardian),
        After: [Phase.Respec(SkillId.BlessedHammer, 2, SkillId.Charge, 1, SkillId.Concentration, 1,
                             SkillId.BlessedAim, 8, SkillId.Vigor, 2), Phase.Range(20, 37, SkillId.BlessedHammer)],
        Stats: StatRule.VitalityAfterGear(energyAt: [12, 13]),
        MaxOrder: [SkillId.BlessedHammer, SkillId.Vigor, SkillId.Concentration, SkillId.BlessedAim]),
    Buffs = [new BuffSpec(SkillId.HolyShield, StateId.HolyShield, From: 24)],
    Mercenary = new(MercenaryKind.DesertMight, MercenaryKind.DesertMight, MercenaryKind.DesertMight, AreaId.LutGholein),
    Belt = new(HealingColumns: 3, ManaColumns: 1, RejuvenationColumns: 0),
    UsesMana = false,
    Survival = SurvivalOptions.Melee,
};
```

(Every id above is a real row of the library's enums; `Phase`, `StatRule` and `SurvivalOptions.Melee` are the
profile helpers of `D2Dotnet.Automation.Characters`.)

### 6.3 Combat roles

- **Ranged** (Sorceress, Necromancer, Amazon, Druid, Warlock): `RangedPositioning` (today's `WayToClearShot`, the
  missile line at `Style.MissileHalfWidth`, cast range from the profile instead of `CastRange = 20`), and the
  tactics `AvoidRetaliation`, `LineOfSight`, `Kite`, `ClearLine`.
- **Melee** (Paladin before respec, Barbarian): `MeleePositioning` (reach and reachability instead of a line of
  fire) and `MeleeSwing`, which walks into reach with the hover held through `IUnitTargeter.Hold`. Today melee is a
  bare `LeftClick` + 250 ms (Combat.cs:131-184), a path that has never run live, so it is proven on the Paladin
  first (stage 44). `CasterMeleeGiveUp` (Bot.cs:2882-2891, "not with the staff" past Normal) applies only when
  `Style.MeleeIsFallback`, so it can no longer gut a melee build.
- **Stationary** (Hammerdin): the default ranged tactics are turned off; `HammerPositioning` stands so the target
  is on the hammers' spiral, in the open.
- **Trapper** (Assassin): `TrapPlacement` lays 5 sentries at one spot and waits nearby.
- **Summoner** (Warlock's demons, a summon Necromancer later): `ISummonStrategy` keeps them up and
  `ITargetSelector` never targets them. `Monsters.IsPet` gains the Warlock's summons.
- Skill elements, area, pierce and missile flags come from `SkillTraits` (read from skills.txt and missiles.txt),
  so any skill of any class works without a hand table. `SkillTraitsTests` prove they equal Combat.cs's
  `Elements`/`PassOver`/`AreaSkills` (106-125) for the Sorceress's skills.
- "Her own missiles" (today `OwnFire` and `player.Class == Sorceress`, Bot.cs:2272-2284) becomes the profile's
  skills' missiles, from missiles.txt.

#### What is cast at whom (since 14 December 2026)

Four services decide it for every class and build, from the game's tables and her profile, never by a check on a class:

| Service | What it decides | From |
| --- | --- | --- |
| `SkillEconomy` | Of her skills of one family (flying at the target, coming down on a spot, a blow), the one that takes the most life for the time and mana it costs, against this target | `SkillDamage` at the total `SkillLevels`, masteries and synergies; the target's life (`MonsterPowers`), resistances, defence and block; cast time and cooldown; mana weighs more the emptier her orb |
| `ShotLead` | Where a missile meets a target on the move | missiles.txt's velocity, how the target moved |
| `BlastForecast` | Where monsters will be when a blast comes down | `SkillTrait.AtItsSpot`, how they moved |
| `CrowdBlast` | When a blast is called down: at her own feet or her mercenary's for a crowd; then one on each place where some stand still or a raiser stands, none twice while one is on its way, before others are shot at and unless one is close by; then where three or more will be | `SkillCooldowns.SeenTo`, options in `CrowdBlastOptions` |

`SummonersFirstSelector` and `SummonerPriority` pass over a target while one of her blasts is on its way to it.

### 6.4 Movement without Teleport

`WalkMobility` is always there. The walking path, door opening and the stuck chain already work for any class
today. Each of the ~25 Teleport-gated branches becomes a capability question, and the walking fallback each already
has becomes the default:

| Today | After |
|-------|-------|
| `TeleportTravel(Player())` branches (Bot.cs:1261-1431) | `IMovement` picks the mobility per hop |
| Hidden wall by Teleport (1456-1458) | `HiddenWallHandler` only if a mobility `CanCrossHiddenWalls` |
| Dodges and curse kiting by Teleport (2332, 2370, 2520-2528) | `IMovement.EscapeAsync`: blink if possible, else walk |
| Boss and Diablo-beam teleports (2567-2593), fight teleports (2681-2817) | same |
| Mephisto moat (QuestsAct3.cs:123-244) | `MephistoMoatTactic.CanUse` needs `Can(Blink)`; otherwise `PlainBossTactic` wins, as the quest's own fallback does today |
| `TopUpMana` before teleports (QuestsAct3.cs:165/173, QuestsAct4.cs:114) | only when the chosen mobility costs mana |
| Teleport bound unconditionally (Bot.cs:70, Quests.cs:916) | bound only when a usable mobility requires it |
| Engagement on the way | nothing fought while a Blink mobility is usable (commit 6ec4b38); otherwise the walk's interjections fight what comes |

A class without Teleport can still buy a Staff of Teleportation (research: levels 20-23). `TeleportMobility`
reads charges from memory, so the staff turns it on with no class code.

### 6.5 Buffs, summons, mercenary

- `ProfileBuffs` casts each `BuffSpec` through `ISkillCaster.CastAtSelfAsync` when its `StateId` is missing, at
  `BuffMoment.Arrival`, `BeforeBoss` and `Lapsed` (checked by the Buffs interjection). Buffs are new behaviour, so
  for the Sorceress Frozen Armor is behind `profile.Buffs` and turned on in its own `behaviour:` commit.
- `ProfileSummons` recasts missing summons when no monster is within 15, and before a boss.
- `ProfileMercenary` hires per `MercenaryPlan` (the default Act 2 on reaching Act 4 Normal, Holy Freeze or Might
  later, the Barbarian's Act 1 Fire Rogue). It never swaps a geared mercenary, always resurrects (budget
  `min(hlvl²/2·15, 50,000)`), and strips his gear before any rehire. `MercenaryItemEvaluator` replaces
  `MercenaryScore`'s borrowed Barbarian needs (ItemRules.cs:360).

## 7. Supervisor and cancellation

### 7.1 The pieces

The "supervisor" is not one class and not a second thread. It is four small pieces on the bot's single logical flow:

| Piece | Does | Replaces |
|-------|------|----------|
| `GoalRunner` (L5) | asks the goal for candidates, picks one through `IActivitySelector` with a reason, runs it, routes interrupts | `QuestRunner.Run` (Quests.cs:836-1084) |
| `IHeartbeat` (L1) | runs the guards (End key, death, arrival, stuck) at each safe point | the side effects inside `Bot.Player()` |
| `SurvivalCheck` (L3) | evaluates `ISurvivalPolicy`, drinks through `PotionDrinker`, throws `LowLife`/`NeedTown` | `DrinkIfNeeded`, called at the same ~12 sites as today |
| `InterjectionRunner` (L3) | runs the wanted `IInterjection`s at a walk step or fight tick, never nested | the inline chores of `WalkToCore` and the re-entrancy flags |

**Safe points** are named, not implicit: each `Walker` step, each `FightEngine` tick, each `IGameClock` wait (once
stage 23 turns it on) and each `IGameState` read made through the `Bot.Player()` forwarder during migration. There
`Heartbeat.Beat()` runs. `SurvivalCheck` stays at today's call sites (UseObject, EnterTownPortal, CastTownPortal,
PickUpNearby, the walk and fight loops). Calling it from every clock wait too is a later `behaviour:` change, made
in shadow mode first.

The `Watchdog` thread only reads (`HeartbeatGapMonitor`, stage 23). It logs `No heartbeat for 1.2 s in Step "..."`
whenever `LastBeat` falls behind 500 ms in a game. That shows any step that would block a potion, so the single-thread model is checked, not assumed.

### 7.2 Interrupts and cancellation

There is one token, the host's (Ctrl+C, supervise.sh's hold file), passed down through every call. A game or an activity has
none of its own: an interrupt ends an activity, and a new game is one of the things its handler may then begin.

- **Cancellation** means "stop, nobody needs this any more": host shutdown. Every async method observes it and every
  `IGameClock` wait checks it. `OperationCanceledException` is never taken for an error to recover from: the run ends there.
- **Interrupts** mean "something happened in the game": `LowLifeException`, `NeedTownException`,
  `TooDangerousException`, `NavigationStuckException`, `CharacterDiedException`, `AutomationStoppedException`, all
  deriving from `AutomationInterruptedException` and carrying a plain-words reason. They are thrown where they are
  thrown today (a heartbeat guard, the survival check, the walker's give-up, `FightNearby`), so every unwind point
  stays where the live fixes expect it.
- `GoalRunner` catches only `AutomationInterruptedException` and hands it to the first `IInterruptHandler` that
  claims it. The handler returns `Resume` (retry the same activity: today's NeedTown rule), `Reselect`, `NewGame`
  or `Stop(exitCode)`. Exit codes stay 0 (done), 1 (stopped), 2 (error) for `supervise.sh`.
- `agent.RunAsync(activity, ct)` gives a script outside the goal runner the same handler chain.

Not chosen: a parallel 100 ms reflex thread. It would add a second input writer, which would interleave belt keys
inside the hover hold window (40 ms before and 200 ms after an `Interact` click) and inside the hook's Shift state.
The live proofs never validated that.

### 7.3 Scopes and when the class is known

The class is only known after entering a game. `GoalHost` therefore works in this order:

1. Process singletons start: install, database, map generator, `GameProcess`, offsets (`GameOffsets.LoadOrScan`
   with the per-build file), `InputHook` (installed before the first input; its guard stays between runs),
   `WindowMessageInput`, `ProcessTuning` (timer resolution and keep-awake, undone on dispose), the reporter, the
   event bus, the stores.
2. `GameEntry` gets past the title screen, picks the character (`ICharacterSelectionPolicy`: offline, last played)
   and enters a game.
3. `CurrentGame.OpenGameScope` (over `GameScopeFactory`) opens one DI scope, reads `MainPlayer.Class` and sets the scoped
   `CharacterContext` (name, class, difficulty, `CharacterProfile` from `ICharacterProfileProvider`).
4. Only those two, the context and the profile, are in that scope. Every role is a **singleton of the game's provider**, the
   ones that read the profile (`IAttackStrategy`, `IPositioning`, `IMobility`s, `IFightTactic`s, `IRestockPlan`...)
   included: they ask `CurrentGame` for it each time and keep nothing of it. `ValidateScopes = true` and
   `ValidateOnBuild = true` in the SampleBot catch a singleton that captures the scoped context.
5. `GoalRunner` runs on over the games. On entering a new one the `IGameLifecycleHandler`s run by their order:
   `GameScopeOnEntry` disposes the old scope and opens the new game's, and `PortalTracker`, `MercenaryService`,
   `RunewordPlanner`, `SellPolicy` and `OldGameForgotten` (for every other role that keeps unit ids or spots of a map)
   clear what held for the old game only. `RoleRegistrationTests` fails on a role that keeps unit ids and is not cleared.

Microsoft's DI scopes are flat, so no nested scopes are used. Character state that must outlive a game lives in a
`CharacterMemory` singleton keyed by character name, or in `IPersistentStore` when it must survive a restart.
Per-call state (`WalkSession`, `FightSession`) is a plain object created by the call, not a DI scope, so a nested
walk (OpenDoorInWay → UseObject → WalkTo) gets its own session and never overwrites the outer path (map, bot-2).

## 8. State

Rule: no mutable static anywhere (enforced by `NoMutableStaticsTests` from stage 69). Each piece of state in the
map's lists gets one lifetime.

### 8.1 Process singletons

| Today | After |
|-------|-------|
| `Bot.Step`, `Why/Because/Reasons`, `Where`, `_lastLog` (Bot.cs:4771-4861) | `ActivityReporter : IActivityReporter`: Volatile fields, the reason stack under its own lock. The statics went at stage 69; the log's lines are `ActivityLog`'s. |
| `Bot.InputCount`, `LastInputAt` (4829-4830; written by GameInput.cs, read by the hang and idle threads unsynchronised) | `InputStats`, owned by the `InstrumentedGameInput` decorator: Interlocked counters, timestamps from `TimeProvider` |
| Overlay's static `Quest`, seven `Func`s, `_status/_statusRead`, `Recent`, `Events` (Overlay.cs:14-117) | `IOverlayContributor` singletons that subscribe to `IAutomationEvents` and read `IGameState`, with a shared `Throttled<T>`; the overlay is a hosted service |
| `ClickTargets.Learned` (ClickTargets.cs:17) + `Shop.TradeHeights` (Shop.cs:15) | one `ILearnedClickStore` (same two files read and written, lock, write-through) |
| `Runewords.KnownSockets` (Runewords.cs:25) | `ISocketCountStore` |
| `StashPanel.Slots` (set by `LoadSlots` from Program.cs:36) | `StashLayout` singleton built from `GameInstall.Files` |
| `OffsetCache` | `IGameOffsetsStore` (file per `ReadBuildTimestamp`) behind `GameOffsets.LoadOrScan` |
| `GameReader.ScanNext` (library static, GameReader.Units.cs:53) | a parameter of the scan: `ScanUnitTables(tables, next)` (stage 13) |
| `SavedCharacters.Folder` (static) | `ISaveFolder` instance |
| `timeBeginPeriod(1)`, `SetThreadExecutionState` (Program.cs:243-246, never reset) | `ProcessTuning : IDisposable`, owned by the host |
| The input hook's guard | `InputHook` singleton; stays installed between runs as CLAUDE.md requires |
| `Bot._newGameForRoute` (once per process, never reset; critic) | **kept once per process**: a `NewGameFallbackBudget` singleton. Making it per game would change behaviour during a move; if wanted, it is a separate `behaviour:` commit |
| `Bot.Healers`, `BossLairs`, `HitAndRun`, `ActBosses` (4177-4198), `QuestRunner.Quests` (Quests.cs:365) | `FrozenSet`/`IReadOnlyList` data: `TownNpcs`, `Acts`, `RetreatOptions.HitAndRunAreas`, `QuestCatalog` |

### 8.2 Character state (outlives a game)

| Today | After |
|-------|-------|
| Waypoint knowledge (Bot.cs:551-618) | `IWaypointRegistry` over `IWaypointStore` (CharacterDifficulty) |
| `CorpseGuard` pending corpse (global, not per character) | `ICorpseStore` (Character); fixes the cross-character leak in its own `behaviour:` commit |
| Too-hard-to-level memory, stones, respec marker (Quests.cs:200, 601-643, 1205) | `AreaDifficultyMemory`, `QuestProgressStore` (same files, then keyed) |
| Chosen character (GameSession.cs:193) | `ICharacterSelectionPolicy`'s store |
| `TownChores._nextBaseHunt`, `_noRepairUntil`, `_noHireUntil`, `_resurrectionCost` | fields of the `HuntBases`, `Repair`, `ReviveOrHireMercenary` town tasks' `CharacterMemory` entry, timed with `TimeProvider` |
| `GoldFarmQuest._requested`, `_target`, `_farming` (GoldFarmQuest.cs:20-61) | `IFundsRequests` (request and target) + `GoldFarmRun` state; the potion policy reads `ActivityContext.Farming` instead of the mutable `bot.NoPotions` |
| Retry escalation (`_hardTries`, `_beatenByBoss`, `_bossTriedAt`, `_bossLifeSeen`, `_lastBeating`) | `EscalatingLevelPolicy` state in `CharacterMemory` |
| `QuestsAct3.OldWeapon` | `WieldScope` returned by `EquipmentService.Wield`; the item id is also persisted, so a restart mid-quest still puts the old weapon back |

### 8.3 The game's (cleared on entering a new one; unit ids are only valid within one game)

Kept by singletons, and cleared by the `IGameLifecycleHandler`s of section 7.3, item 5 ("cleared" below).

| Today | After |
|-------|-------|
| `TownChores._refusedByMercenary`, `_refusedKinds`, `_whyLogged` (never cleared: a latent bug) | `MercenaryService`, cleared (the clearing per game is the `behaviour:` commit of stage 39) |
| `StashPanel.ToSell` | a list inside one visit's `TownContext` |
| `StashPanel._summarized`, `TownChores._besideSince`, `_nextEntry` | `TownVisitState` |
| `Bot._givenUp`, `_unhurtGiveUps`, `Runewords._refused` | `TargetBlacklist`, `RunewordPlanner`, cleared |
| `_portalArea` (only `ExitAndRetry` clears it) | `PortalTracker`, cleared: every new-game path clears it, which fixes the six divergent exit paths |
| `_avoided`, `_lastRetreat` | `Retreat` state. Avoidance is per game today; it stays per game |
| `_badLandings`, `_noTeleportPath` | `TeleportPlanner` cache |
| Failed warps, failed seams, stuck warps, failed waypoints | `NavigationMemory` |
| The act map | `ActMapCache` keyed by (seed, difficulty, act), so a new game's is another |
| `QuestsAct5._wavesBegunAt` | `BaalWavesTactic` state |
| `Combat._seen` (monster stillness), `_lastSelfMeteor` | `MonsterMotionTracker`, `SorceressMeteorTactics` state |
| `_cursedSince` | `CurseEvasion` tactic state (since 2026-12-14: whether she hopped for the curse) |
| `_lastPotion`, `_lastHealing`, `_lastMana`, `_lifeAtHealing`, `_lastRejuvenation`, `_lifeSeen` | `PotionDrinker` state and `VitalsHistory` (read by `DiabloBeamDodge` through the interface, not by hidden coupling) |
| `LastFlinch` | `PlayerStateTracker` |
| The seals open and the seal bosses dead | `ChaosSanctuaryProgress`, forgotten with the game |
| `Bot._travelling` | a field of `MoveContext` (per call) |
| `_walkPath`, `_teleportPath` | `WalkSession` (per call) |
| `_usingObject`, `_openingDoor` | gone: `InterjectionRunner` never nests |

## 9. The SampleBot after

The SampleBot holds its goal, its options and where its two farming activities come in, and nothing about how: 394 lines in
four files (`SampleBotServicesTests` and `GenericHostTests` keep it so).

| File | Holds |
|------|-------|
| `Program.cs` | The Generic Host: `BotOptions` from the configuration (the old flags, `D2_RUN`, `D2_HANG`), the `GoalHost` as its service, the timer and keep-awake (`ProcessTuning`), the exit code. |
| `BotOptions.cs` | The options and the flags' names. |
| `SampleBotServices.cs` | `AddSampleBot`: the SampleBot's choices, then the library's defaults. |
| `GoalHost.cs` | The run: the game attached, its provider built, she in a game, then what the options ask for (the quests, `--town`, `--new-game`, `--plan`, a command of the tool...). |

```csharp
// src/SampleBot/SampleBotServices.cs, shortened: WHAT.
public static IServiceCollection AddSampleBot(this IServiceCollection services) => services
    .AddSingleton(new ClockOptions { BeatOnWait = true })               // every wait a safe point
    .AddSingleton<ILearnedClickStore>(...)                              // Akara's measured Trade height before any is learned
    .AddSingleton(sp => PlacedActivity.First(new GoldFarmRun(...)))     // broke: gold before anything else
    .AddSingleton(sp => PlacedActivity.AfterActivity(new BossRun(..., BossRuns.CountessForRunewordRunes, ...),
        a => a is RespecActivity))                                      // Countess runs after Akara's respec
    .AddSingleton(sp => Goals.CompleteEachDifficulty(QuestScope.AllQuests, sp.GetRequiredService<QuestCatalog>(),
        sp.GetServices<PlacedActivity>()))                              // every quest, side quests included
    .AddD2Automation()                                                  // L1-L5, every default role (TryAdd)
    .AddCharacterProfiles();                                            // 8 classes; chosen from the game

// src/SampleBot/GoalHost.cs, shortened: the game's provider, made once the game is attached.
using var game = GameInstall.Open(options.InstallPath);
using var log = new RunLog(Console.Out);
using var attached = GameAttachment.Attach(new() { InstanceName = "SampleBot", ReadOnly = options.Plan, Record = options.Record }, ...);
using var provider = new ServiceCollection()
    .AddRunLog(log).AddD2Dotnet(game).AddSampleBot()
    .AddAttachedGame(attached)                                          // the window, the hook's input, memory targeting
    .AddGameEntrance().AddGameWatchers()
    .AddProofTrail(o => (o.Enabled, o.Seconds) = (options.Trail, options.TrailSeconds))
    .AddOverlay()
    .BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
if (await provider.GetRequiredService<GameEntrance>().EnterAsync(ct) is not { } context)
    return 1;
provider.GetRequiredService<CurrentGame>().OpenGameScope();             // her class read, her profile chosen
await provider.GetRequiredService<QuestRunner>().RunAsync(cancellationToken: ct);
```

Where it differs from the first sketch, and why: the game's provider is not the host's, since which input is registered
depends on whether the hook went in; the host gets no raw arguments (`BotOptions` turns the old flags into configuration,
as a flag after a flag would be taken for its value); and the goal is each difficulty in turn (`CompleteEachDifficulty`):
once nothing is left to do on one, `QuestRunner` goes on to the next and runs the goal again. Any other goal ends the run
when none of its candidates is due.

The library's goals (`Goals`): `CompleteGame(upTo, scope, catalog, extras)`, `CompleteDifficulty(scope, catalog, extras)`,
`CompleteEachDifficulty`, `CompleteAct`, `ReachLevel`, `ObtainRuneword` and `Only`. The first three offer the catalogue's activities in order (the respec,
the rewards and the waypoints among the quests) with the extras (`PlacedActivity`) in their places.

The town routine, levelling and binding skills are not candidates. The selector puts levelling first when the
level is below `IRequiredLevelPolicy`. `ActivityPreparation` does the rest before each activity (heal, spend
points, bind skills, rewards, books, the town visit), as the old `QuestRunner.Run` did.

## 10. The whole system

The types as they are. The README and `docs/explanation/layers.md` show the same diagram; `DocsTests` keeps the three alike and
fails on a type that is not there.

```mermaid
%%{init: {"flowchart": {"wrappingWidth": 420, "nodeSpacing": 25, "rankSpacing": 35, "subGraphTitleMargin": {"top": 5, "bottom": 20}}}}%%
flowchart TB
    subgraph SB["SampleBot (WHAT)"]
        P["Program, GoalHost<br/>the composition root"]
        G["SampleBotServices, BotOptions<br/>every quest of each difficulty in turn<br/>GoldFarmRun when broke, BossRun at the Countess"]
    end

    subgraph DI["D2Dotnet.Extensions.DependencyInjection"]
        ADD["AddD2Automation, AddCharacterProfiles,<br/>AddGameEntrance, AddGameWatchers"]
        SC["CurrentGame, GameScopeFactory:<br/>one GameScope per game"]
    end

    subgraph AUTO["D2Dotnet.Automation (HOW)"]
        AG["GameAgent: the library behind one object, for scripts"]
        subgraph L5["L5 Goals: what she is after"]
            GR["QuestRunner, GoalRunner"]
            GR --> GL["IGoal,<br/>made by Goals"]
            GR --> SEL["IActivitySelector,<br/>IRequiredLevelPolicy"]
            GR --> IH["IInterruptHandler<br/>chain"]
        end
        subgraph L4["L4 Activities: one thing to do"]
            Q["Quests, Act1 to Act5<br/>QuestActivity, QuestSteps,<br/>each act's IBossTactic"]
            TR["Town visits<br/>TownRoutine, ITownTask"]
            LV["LevellingActivity, RespecActivity,<br/>RewardsActivity, CollectWaypointsActivity,<br/>ObtainRunewordActivity"]
            FR["Farming<br/>GoldFarmRun, BossRun,<br/>IFundsRequests"]
            Q ~~~ LV
            TR ~~~ FR
        end
        subgraph L3["L3 Actions: how it is done"]
            CMB["Combat<br/>FightEngine, IFightTactic, IAttackStrategy,<br/>ITargetSelector, IPositioning, BossFighter,<br/>IBuffStrategy, ISummonStrategy"]
            MOV["Movement: IMobility<br/>WalkMobility, TeleportMobility,<br/>BladeWarpMobility, LeapMobility"]
            NAV["Navigation<br/>ITraveler, IWalker, IInterjection,<br/>IStuckHandler, WarpTraveler"]
            SUR["Survival<br/>ISurvivalPolicy, PotionDrinker,<br/>Retreat, DeathRecovery"]
            TWN["Town and Items<br/>ShopService, StashService, MercenaryService,<br/>HoradricCube, IItemEvaluator, RunewordPlanner"]
            SES["Session, Build, Interaction<br/>GameSessionManager, PointSpender,<br/>NpcInteractor, LootCollector"]
            CMB ~~~ SUR
            MOV ~~~ TWN
            NAV ~~~ SES
        end
        subgraph L2["L2 Steps: one click, key or cast"]
            IN["IGameInput, IUnitTargeter,<br/>IInputHook"]
            SK["ISkillCaster,<br/>ISkillHotkeys"]
            PN["Panels: InventoryPanel, StashPanel,<br/>VendorPanel, WaypointPanel, NpcDialog"]
        end
        subgraph L1["L1 World: the game as read"]
            GS["IGameState:<br/>pure reads"]
            HB["IHeartbeat,<br/>IHeartbeatGuard"]
            CK["IGameClock:<br/>every wait"]
            WG["WorldGrid, ActMapCache,<br/>IWaypointRegistry, ThreatTracker"]
        end
        subgraph X["Beside every layer"]
            CH["Characters<br/>CharacterProfile, one per class"]
            DG["Diagnostics<br/>IAutomationEvents, IActivityReporter,<br/>ProofTrail, Watchdog, HangProbe, IdleMonitor"]
            PS["Persistence<br/>IPersistentStore, JsonFileStore"]
            CH ~~~ DG ~~~ PS
        end
        AG --> L5
        L5 --> L4 --> L3 --> L2 --> L1
        L3 -. reads .-> CH
    end

    subgraph WIN["D2Dotnet.Automation.Windows"]
        GA["GameAttachment:<br/>the game found or started, and hooked"]
        MT["MemoryUnitTargeter,<br/>HoveredUnitOverride"]
        WM["WindowMessageInput,<br/>GameWindow"]
        HK["InputHook:<br/>hooks inside the game"]
        GA --> HK
        MT ~~~ WM
    end

    subgraph CORE["D2Dotnet (facts, no dependencies)"]
        F["Files and Data<br/>GameInstall, GameDatabase,<br/>SkillTraits, RunewordCatalog"]
        M["Maps<br/>MapGenerator,<br/>GeneratedAct, MapGrid"]
        R["Memory<br/>GameProcess, GameReader,<br/>GameOffsets"]
        GM["Game<br/>GameSnapshot, ItemGrid,<br/>MonsterTraits, GearValue"]
        F ~~~ R
        M ~~~ GM
    end

    OV["D2Dotnet.Overlay<br/>OverlayHost, IOverlayContributor"]
    TL["D2Dotnet.Tools<br/>d2dotnet data, map, probe, re, run"]
    GAME[("Diablo II: Resurrected<br/>process and window")]

    G --> P
    P --> DI
    DI -- registers --> AUTO
    DG --> OV
    L1 --> CORE
    L2 -. implemented by .-> WIN
    TL --> WIN
    R -- reads --> GAME
    WIN -- plays --> GAME
```

## 11. Docs site and README

- **DocFX 2.82** with `docs/docfx.json` (the .NET 10 SDK pinned in `global.json` is what 2.82 needs), installed as
  a local tool. The metadata step covers `D2Dotnet`, `D2Dotnet.Automation`, `D2Dotnet.Extensions.DependencyInjection`
  and `D2Dotnet.Automation.Windows`, with `EnableWindowsTargeting=true` on the Linux runner. `docs/_site` and
  `docs/api` are gitignored. CI runs `docfx --warningsAsErrors`, so a broken `cref` fails the build.
- **Articles, by Diátaxis**: *Getting started* (a bot for any class in 15 lines); *How-to* (inject an attack
  strategy, add a class profile, write a quest with `QuestSteps`, add a town task, add a boss tactic, use
  `GameAgent` from a script); *Explanation* (layers, safe points and interrupts, scopes and state, plus the existing
  `design.md`, `maps.md`, `memory.md`, and one article per encounter: Duriel, Mephisto's moat, the seals, the
  Ancients, the Baal waves); *Reference* (the generated API).
- Every role interface carries `<summary>`, `<remarks>` naming its defaults, and an `<example>` with `<code>`. The example
  is `<code source="..." region="...">`: a region, named as the interface, of `docs/samples/Roles`.
- **No sample is written twice, and all are compiled**: `docs/samples` is a project of the solution, whose regions the
  articles include (`HowTo`) and the API reference shows (`Roles`). `maps.md`, `memory.md` and `design.md` are read on GitHub
  too, so they hold their code, and `Library.cs` compiles the same. `DocsTests` checks all of it.
- `.github/workflows/docs.yml`: build (every push and pull request) and deploy (`main` only) jobs, `actions/setup-dotnet` with `global-json-file: global.json`,
  `actions/upload-pages-artifact` and `actions/deploy-pages`, with Pages set to "GitHub Actions".
- **README**, show first: a whole bot (Getting started's, a sample that is compiled), then the mermaid diagram of section 10
  (the same source renders on GitHub and in DocFX's modern template), then five highlight bullets, the main types with one
  line each, two more samples, what the SampleBot does, and the link to the site. The NuGet packages have a README of their
  own (`src/PACKAGE.md`), with no mermaid and only absolute links.

## 12. Migration plan

### 12.1 Rules for every stage

- **One sitting, one stage.** Each stage is a branch of a few commits that one engineer finishes in one sitting. It
  ends with the solution building, the tests green (filtered: `--filter "FullyQualifiedName!~D2Dotnet.Tests.Maps"`,
  every command wrapped in `timeout`), and the bot playing.
- **Live proof.** Every stage that touches behaviour ends with a `--trail` run of what it touched. The engineer
  looks at the screenshots, checks they show what the log claims, and shows the telling ones (start, mid-fight,
  kill, quest done, anything that went wrong) as the run goes. The Idle and Slow lines are compared with the
  baseline of stage 1: a new stretch over 200 ms is a regression that blocks the stage.
- **Swapping while the bot runs.** Build to another folder with `-o` (the `bin` folder is locked while the bot
  runs), never at the same time as a swap build (they share `obj`), then swap through `supervise.sh`'s hold file.
- **Strangler forwarders.** When code moves, the old member on `Bot` stays as a one-line forwarder, so the quest
  and town files keep compiling. Forwarders are deleted at stage 69 (done: `Bot` is gone).
- **Migration seams.** Code that moves into the library before something it calls has moved calls it through a
  seam interface in `D2Dotnet.Automation.Migration` (for example `ILegacyFight { void FightNearby(); }`),
  implemented by `Bot`. A seam lists only the members still needed, is the only exception `LayeringTests` allows,
  and disappears when its last member moves. No `InternalsVisibleTo` bridge into the SampleBot is used. (Since stage 69
  there is no seam and no exception.)
- **Verbatim first.** A move changes namespaces, turns `Bot` parameters into constructor dependencies and statics
  into instance members. It changes nothing else, and the comments move with the code. A behaviour change is its own
  commit (`behaviour: ...`) with its own live proof. A rewritten decision runs in shadow mode first.
- **Golden tests before a move.** Any pure decision a stage moves is pinned by a golden test over recorded
  snapshots before the move, and must still pass after it.
- **Any problem seen in a live check is fixed at its root** before the stage closes (CLAUDE.md), with the evidence
  (log, screenshots, memory, a diagnostic line) in the commit message.

### 12.2 Stages

(Each stage as it was planned, then what was done. Where one says *scoped*, section 7.3 has what came of it.)

**Phase A: safety net**

1. **Baseline and test project.** Create `tests/D2Dotnet.Automation.Tests` (xUnit, net10.0-windows, references
   SampleBot; add `InternalsVisibleTo("D2Dotnet.Automation.Tests")` to SampleBot.csproj; a test-only grant, not a
   bridge between products) and add it to `D2Dotnet.slnx`. Record a baseline: a `--trail` run from the Den of Evil
   to Andariel, with its Idle/Slow lines and teleport hop telemetry saved as `tests/baselines/act1.txt`.
   *Working:* no production change. *Verify:* the empty test project runs in CI; the baseline file exists.
   *Done:* the character was past Act 1 Normal (a level 56 Sorceress in Nightmare), so `act1.txt` records what she
   did then on the stage's build: town chores, Khalim's Will at Travincal, and three Countess runs through the Act 1
   Black Marsh, Forgotten Tower and Tower Cellar. `tests/baselines/baseline.sh <run.log>` makes such a file from any
   run log, so a later stage's run is compared in the same form. CI ran on ubuntu-latest and failed at the build (the
   SampleBot targets net10.0-windows); it runs on windows-latest now, where the new test project runs.
   *Problems the baseline run showed* (it is the old code's run: 391 Idle lines over 200 ms, 7 Slow lines). Fixed at
   their root before the stage closed, each in its own `behaviour:` commit with its evidence: the 27 s beside Asheara
   (and 5 s at the start) was `Runewords.Wanted` writing every made-up base into `known-sockets.txt` (438 of its 772
   lines) and reading the inventory again for each of hundreds of bases, now 274 ms; the five ~1 s "Slow attack
   start" lines were `AimHeightFor` searching the screen for a new kind of monster's height while the hook already
   holds the target as the hovered unit, now skipped with the hook in; "walking to on through KurastDocks" reads
   "walking on through KurastDocks". The run after them (run1367) had no Slow line, 14 kills without a slow start, and
   a longest town Idle of 10 s (the game's start) instead of 41 s. *Open, each with its plan:* (a) the High Council
   in Nightmare: big blows (76% to 20% in 2 s) right after a Teleport cast that did not move her, so retreats and new
   games, and Khalim's Will takes several tries. The retreats are the rule written for the Council (out at 60% with a
   SuperUnique near; Act3TheBlackenedTemple's first try was that rule at 57%, life lost picking up the flail), not a
   wasted trip; the failed casts are the defect, and their line now logs her modes and the hovered unit, to find why
   before stage 28 (mobility) moves that code. (b) 3 to 6 s at each vendor while the shops are looked over (dialog,
   goods read, fixed sleeps), and 6 to 15 s "across a load" at each waypoint: cut at stages 22 and 37 (vendor panel,
   town pipeline), measured against this baseline. (c) Idle stretches of 0.2 to 2.6 s inside the Council fights
   (curse dodging, hit recovery): at stages 34 to 36 (combat). A later stage's run must not add to these.

2. **Snapshot recorder.** Add `SnapshotRecorder` and a `--record` flag to SampleBot. It writes each `GameSnapshot`
   read plus every input sent as JSON lines under `%LOCALAPPDATA%\D2Dotnet\recordings`, through a bounded
   `Channel` drained on a background thread, with a source-generated `JsonSerializerContext` in the SampleBot (the
   library stays reflection-free).
   *Working:* opt-in only. *Verify:* a `--record --trail` run through Act 1 shows no new Idle/Slow line over the
   baseline; a recording replays into `FakeGameState` in a test.
   *Done:* the bot never reads a whole `GameSnapshot`: it reads the parts it needs (`ReadMainPlayer`, `ReadInventory`,
   `ReadMonsters`... about 400 sites, the overlay's thread too). So the recorder sees every part as it is read: the
   library's `GameReader` got an `Observer` (`IGameReadObserver.Observed(read, value)`, a null check when none is set)
   called by each public read (`ReadSnapshot` included, and the missiles and level warps, which are no part of a
   snapshot). A review found the first cut had left out the reads outside the snapshot's parts, two of which the bot
   decides on: `IsInGame` (the game-session flow) and `ReadRoomCollisions` (the live collision laid over the walk grid
   twice a second). They and the rest (`IsPlayerInWorld`, `IsOnline`, `IsLegacyGraphics`, the character names,
   `ReadOnlineGame`, `ReadTerrorZones`, `ReadLevelRooms` and the diagnostic reads) are observed now too; a room's
   collision words are written as base64, and `FakeGameState` puts each into the snapshot or keeps it
   (`RoomCollisions`, `LevelRooms`, `Last` by name). Inside `ReadSnapshot` these are read unobserved and seen in
   the snapshot. `SnapshotRecorder` (SampleBot) is that observer: the reading thread only hands the value to a bounded
   `Channel` (a full one drops and counts, never waits); its own background thread serializes with the
   source-generated `RecordingJson` (computed properties left out, a `StatList` as `[stat, value(, layer)]`) and
   writes a line per part, a part read again unchanged written once. The inputs go through `RecordedGameInput`, a
   decorator of `IGameInput`, and `ClickTargets.Interact` notes the unit it makes the hovered one ("Target"). Files are
   `%LOCALAPPDATA%\D2Dotnet\recordings\<yyyyMMdd-HHmmss>.jsonl`, kept two days within 1 GB like the trails.
   `SnapshotRecording.Read` reads them back (a last line cut short by a stop is left out), and the test project's
   `FakeGameState` replays them: each part read put into the snapshot of that moment (`Moments` for stage 3), the
   inputs kept in order. `SnapshotRecorderTests` round-trip every part; a live recording is replayed by the same test
   project with `D2DOTNET_RECORDING=<file>` (none is committed: it holds the character's and the game's names).
   *Live proof* (`tests/baselines/stage2-record.txt`): a `--record --trail` run of the Act 1 Nightmare Countess rune
   runs, the route of `act1.txt`'s second half (Act 1 Normal is past for her). Its first 10 minutes made a 50 MB
   recording of 9,112 entries (7,852 reads, 1,260 inputs, 0 dropped) that `A_live_recording_replays` replayed into
   `FakeGameState`. Its Idle and Slow lines are the baseline's kinds and sizes: town Idle at most 11 s (baseline 41 s),
   field 4.7 s (6.8 s), across a load 32 s (37 s). It has no Slow line of a kind the old code's runs lack (the 54 s
   "picking up on the way" held a town trip to sell, logged on its own). `baseline.sh` had missed the
   `Slow: ... on the way` lines (it looked for `Slow ` with a space); it counts them now, and `act1.txt` was made again
   with them (17 Slow lines, not 7). The recordings cost about 300 MB an hour, and all of them stay within 1 GB.

3. **Golden tests of today's decisions.** Over the recordings, pin `ClassCombat.Choose/StopsAtFirstHit/CanHurt`,
   `CharacterBuild.NextStat/NextSkill`, `NextTeleport/CanTeleportBy`, `MakeRoomFor`, `IsWanted`,
   `ItemRules.Score/IsUpgrade/IsToSell`, `Runewords.BestFor/Wanted`, the `QuestRunner.Next` order and
   `Shop.BeltLayout`. Methods that need a `Bot` get a test-only `Bot` built on `FakeGameState` + `RecordingGameInput`.
   *Working:* tests only. *Verify:* each test fails when the decision it pins is changed by hand.
   *Done:* `tests/D2Dotnet.Automation.Tests/Golden`. A `Bot` reads through its `GameReader`, a sealed class over a game
   process, so a test-only `Bot` could not be built on `FakeGameState` with tests alone: the library got one seam,
   `IGameReadSource` and `GameReader.Source` (when set, each public read answers from it and reads nothing of the
   process; null in the bot, one null check per read, no behaviour change).
   `TestBot` builds a real `Bot` whose reader answers from a `ReplaySource` (a recorded moment, with the player, menus,
   quests, inventory, monsters or map put in its place for a variation), whose input is a `RecordingGameInput` (kept,
   sent nowhere; a test can answer an input as the game would) and whose window is a hidden 1280 by 720 one. The
   moments are `Golden/moments.jsonl.gz` (450 KB): 68 moments (35 fights, 12 with loot on the ground, 12 in town, 9 in
   the field) picked from two live recordings of the Act 1 Nightmare Countess runs and town visits by
   `GoldenMomentsExtraction` (`D2DOTNET_EXTRACT_GOLDEN=<recordings>`), each moment the parts of the game state then,
   written as a recording, the character's name and portal owners replaced by "Golden", the online game and the
   character screen's names left out. `DecisionGoldenTests` asks each decision over them and writes the answers, a line
   each, to `Golden/<decision>.txt` (`D2DOTNET_UPDATE_GOLDEN=1` writes them anew: for a `behaviour:` commit, the
   change read in the diff): `ClassCombat` (Choose with and without a target, StopsAtFirstHit, ResistanceAgainst, CanHurt,
   Melees at each fight, as recorded and with her mana gone), `CharacterBuild` (at each moment, and a character with no
   points spent at levels 1 to 75, her points spent one after the other as the build asks), `Teleport` (CanTeleportBy over
   the subtiles round her for two window shapes; NextTeleport and the path it finds to the level warps and far points
   round her), `MakeRoomFor` (the first item dropped for 1x1 to 2x4, with and without kept items, from each recorded
   inventory; the test stands in for the game: the inventory key opens the panel, a click into it lifts the item),
   `IsWanted` (each item on the ground, and a potion of each kind at her feet with 0 to 12 carried; the selling trip a
   valuable item with no room starts is left out), `ItemRules` (Score, Gain, IsUpgrade, IsToSell, and IsToSell as if
   carried, of every item seen; what she wears with 1 to 15 more Vitality or Fire Resistance), `Runewords` (BestFor of
   every base seen, Wanted at each moment whose runes or gear differ), `QuestRunner` (the order of the quests; Next at
   each town moment and with the quests done up to each quest of the game, the Countess runs due and waiting) and
   `BeltLayout` (each act's town, nothing done, all done and each poison or thawing boss next). Private members are
   called by reflection, so no visibility changed; a move renames the call, not the answer. The data is the installed
   game's (Blizzard's tables are never committed): where it is not installed (CI) the golden tests are skipped with the
   reason (`GoldenFact`, a fact that sets its Skip), so a run shows that nothing was checked rather than passing; the
   game's data cannot go to CI, so they are run on a machine with the game, before each move is pushed. They take a minute. The decisions read what the bot has learned (`known-sockets.txt`
   for a base whose sockets do not read, `respec-used-*.txt`, `too-hard-to-level.txt`), and a socket count a recorded
   item shows is written to `known-sockets.txt` as the bot would write it: so the tests are kept off the live bot's
   files. The bot's files are found through `BotFiles.Folder` (`%LOCALAPPDATA%\D2Dotnet`, or the folder
   `D2DOTNET_DATA` names, read once); the test assembly's module initializer (`BotDataFolder`) points it at a new
   folder of the test run holding a copy of `Golden/data` (those stores as they were when the answers were written),
   so an answer changes only with the code or that committed copy, and what a test writes lands in the copy. The
   replaced name keeps the files named by the character (waypoints, Cairn Stones) out. Stage 13 makes these stores.
   The quest list is static and the
   Countess quest keeps its target and next round in it (a mutable static for `NoMutableStaticsTests`): the test resets
   them before each question. *Verify* (15 decisions changed by hand, one at a time, each test run, the change undone):
   Choose with a pack of 4 round the target instead of 3, StopsAtFirstHit with the pass-over skills inverted, CanHurt
   immune from 50 resistance instead of 95, NextStat's Strength only while strictly below the rest, NextSkill's step
   reached only past its level, CanTeleportBy 30 across instead of 34, NextTeleport walking a last hop under 30 instead
   of 8, MakeRoomFor's potion costing 1 instead of 3, IsWanted's potion reserve 3 instead of 11, a belt row's Score 12
   instead of 10, IsUpgrade needing 5 more gain, IsToSell keeping normal items, Runewords worth making from 600 instead
   of 8, Next taking the last quest not done, and BeltLayout's antidotes only past 4: every one failed its test, naming
   the first line that differs. (The first cut missed the potion reserve, the upgrade margin and normal items to sell:
   the moments held no carried potion count near 11, no gain near the margin, no normal item carried; the potion, gain
   and carried variations were added for them.) *Found:* `Choose` returns `AttackSkill` (0) instead of null when no
   attack skill is usable (her mana gone) and the target is weak or in a pack: the `FirstOrDefault()` of an empty list
   is a default tuple whose skill 0 passes `is { Skill: not SkillId.None }` (None is -1). The burst then right-clicks
   with whatever her right skill is (Teleport) instead of the left skill. Pinned as it is here; fixed at stage 6 (f).

4. **Architecture tests and banned APIs.** Add `LayeringTests`, `NoMutableStaticsTests` and
   `NoSwallowedInterruptsTests` in report-only mode (they print and pass). Add `Microsoft.CodeAnalysis.BannedApiAnalyzers`
   with a `BannedSymbols.txt` banning `SetCursorPos`, `SendInput`, `mouse_event`, `keybd_event`,
   `SetForegroundWindow` and `SetFocus` everywhere except `InputHook.cs` (enforced now).
   *Working:* no behaviour change. *Verify:* build green; adding a `SendInput` import fails the build.
   *Done:* BannedApiAnalyzers bans a member by its documentation id, which names the type that declares it, so it
   cannot see a P/Invoke a file declares for itself (`[DllImport("user32.dll")] static extern uint SendInput(...)` in
   any class): a ban of `M:*.SendInput` matched nothing, and a ban of a CsWin32-style `Windows.Win32.PInvoke.SendInput`
   without its parameters matched nothing either (both tried). So the ban is in two parts, both wired into every
   project by `Directory.Build.props` and both errors. `BannedSymbols.txt` (BannedApiAnalyzers 5.6.0, RS0030) holds the
   framework members that move the pointer, type or take the focus: `Cursor.Position` and `Cursor.Clip`, `SendKeys`,
   `Control.Focus`, `Form.Activate`. `BannedNativeImports.txt` holds the native APIs, read by the repository's own
   analyzer `analyzers/D2Dotnet.Analyzers` (`BannedNativeImportAnalyzer`, D2D0001): any `DllImport` or
   `LibraryImport` whose entry point (or name, when none is given; an A or W suffix is the same API) is listed fails
   where it is declared, generated code included (CsWin32's imports), a partial `LibraryImport` reported once. The
   list is the plan's six plus the rest of `NoRealInputTests`' list (`SetPhysicalCursorPos`, `BlockInput`, `ClipCursor`,
   `AllowSetForegroundWindow`, `BringWindowToTop`, `SwitchToThisWindow`, `SetActiveWindow`). `InputHook.cs` needs no
   exemption: it names these APIs only as strings to `GetProcAddress` (to block the game's own calls), which is no
   import, so none was made. *Verified:* a probe file in the SampleBot with a `LibraryImport` of `SendInput`, a
   `DllImport` of `SetForegroundWindow` under another name (`EntryPoint`), a `LibraryImport` of `keybd_event` and a
   generated `Windows.Win32.PInvoke.SetCursorPos` failed the build with D2D0001 on each; one setting `Cursor.Position`
   and `Cursor.Clip`, calling `SendKeys.SendWait`, `Focus()` and `Activate()` failed with RS0030 on each; without it
   the solution builds. The three tests are in `tests/D2Dotnet.Automation.Tests/Architecture`, each with an
   `Enforcing` constant (false) that its stage flips: they print through the test output and pass
   (`--logger "console;verbosity=detailed"` shows it). `LayeringTests` reads the `using` directives of each file by
   the namespace it declares (section 3.2's table; same layer and below allowed, cross-cutting only L1, the
   `Migration` seams free, a namespace the table lacks an offence) and that the facts library uses no automation
   namespace: 102 facts files today, no offence (no automation project yet). `NoMutableStaticsTests` reads the
   compiled assemblies (D2Dotnet, SampleBot, and each automation assembly once beside the tests), leaving out
   constants, compiler-made types and fields, and source generators' types: 239 today (152 in D2Dotnet, mostly the
   map engine's tables and arrays; 87 in the SampleBot: `Bot.Step`/`Where`, `InputCount`, the overlay's feeds,
   `GoldFarmQuest`'s fields, the `HashSet` and `Dictionary` tables). `NoSwallowedInterruptsTests` reads the SampleBot's
   and the automation projects' sources with comments and strings blanked: of 73 catch clauses, 16 take every
   exception, interrupts included (`Bot.cs:1197`'s `when (e is not BotStopped)` among them, and the overlay's and
   probes' bare catches), and 30 catch an interrupt by name, which only an `IInterruptHandler` may from stage 51. A
   filter passes when it carries `is not AutomationInterruptedException`, rejects each of today's interrupts by name,
   or accepts only named exceptions that are none of them.

5. **Split Bot.cs into partial files.** `Bot.cs` becomes `Bot.Core.cs`, `Bot.Travel.cs`, `Bot.Waypoints.cs`,
   `Bot.Walk.cs`, `Bot.Teleport.cs`, `Bot.Fight.cs`, `Bot.Monsters.cs`, `Bot.Objects.cs`, `Bot.Portals.cs`,
   `Bot.Loot.cs`, `Bot.Survival.cs`, `Bot.Retreat.cs`, `Bot.Tables.cs`, `Bot.Diagnostics.cs`, `Bot.Exceptions.cs`.
   Text is cut and pasted, nothing else.
   *Working:* same class, same members. *Verify:* `ildasm` output of SampleBot.dll before and after differs only in
   member order; a short live run.
   *Done:* each of the class's 272 member chunks (a member with its comments, or a run of fields with no blank line
   between them) went whole, in its old order, to the file of its concern; the section markers (`// ---- Fighting ----`
   and the rest) went with the first chunk after them. Where a section mixed concerns the chunks were split by member:
   `Enemies`, `GivesExperience`, `ShocksWhenHit`, `IsImmune`/`IsDeadly`/`Resistance`/`InTheWay`, `PresetMonster` and the
   aim-height calibration in `Bot.Monsters.cs`; the doors in `Bot.Objects.cs`; death and the corpse, the belt refill and
   the mercenary in `Bot.Survival.cs`; `ExitAndRetry`, `SellingTrip`, `GoRepairWhenBroken` and `Retreat` in
   `Bot.Retreat.cs`; the static tables (`NpcTowns`, `DangerousCurses`, `BossLairs`, `HitAndRun`, `ActBosses`, `Healers`)
   in `Bot.Tables.cs`; the input (`Aim`, `Press`, `KeyOf`), `Distance` and the settings properties in `Bot.Core.cs`
   with the constructor. The exception types are in `Bot.Exceptions.cs`. Line numbers this plan gives as `Bot.cs:N`
   are those of `Bot.cs` before the split (commit e687ef5). *Verified:* ildasm (NETFX 4.8 tools) of both builds,
   compared block by block (every method, property, event, field and type as a multiset, the ordinals in
   compiler-made names such as `<Fight>b__123_0` and `DisplayClass123_0`, the data-blob addresses and the
   state-machine attributes' type-name blobs set aside, since they follow member order): 8714 blocks each, all equal
   but the instance and static constructors, whose instructions are the same multiset in another order (the field
   initializers run in file order now). No initializer reads another field across files (instance initializers
   cannot; the one static that reads another, `HitAndRun` from `BossLairs`, is in the same file, after it). Build
   with no warning, the filtered tests green, and a live run on the split build (run2076: Khalim's Will at Travincal,
   a Council member killed, out at 49% by the Council rule, then gold farming in the Pit). *Problem the live check
   showed,* fixed at its root in its own `behaviour:` commit: on the way from the Black Marsh into the Tamoe Highland
   she opened a chest just back over the seam (an object of the Black Marsh, which the game shows from the Highland),
   crossed back, and the way to the Pit's entrance was then looked for in the Black Marsh ("Could not find the entrance
   to PitLevel1", a town portal and the waypoint, three times in run2076 and in the runs before it); chests and shrines
   on the way are now only those of the level she stands in (run2107: Tamoe Highland to Pit Level 1 in 4 s).

6. **Latent bugs, one commit each.** (a) The braces at Bot.cs:94-97 (`Items.Difficulty`/`IsRunewordBase` run on
   every `Act` get); (b) the braces at Bot.cs:2569-2571 (`MoveTo(escape[^1])` after a successful teleport);
   (c) `AimHeightFor`'s `>= 1` against the documented three misses (4615); (d) the hook null-forgiven under `--plan`
   (Program.cs:233-240); (e) `D2_TELERANGE` wrongly exempt from the single-instance mutex (212); (f) `ClassCombat.Choose`
   returning `AttackSkill` with no skill usable against a weak target or a pack (found by stage 3's golden tests: the
   default tuple of an empty list), so a burst right-clicks her right skill instead of the left skill (its `ClassCombat`
   golden lines change with it). Delete the dead `DoorsOnLine` and `Spiral`.
   *Working:* each is a `behaviour:` commit. *Verify:* per commit, a live run of the case (a fight with an escape for
   b, a door-heavy area for c, `--plan` for d, a fight with her mana gone for f).
   *Done:* one `behaviour:` commit for each of (a) to (f), and one deleting `DoorsOnLine` and `Spiral` (nothing called
   them). (a) The two lines now run only when the act is generated anew. (b) After a hop away from a boss she stays
   where she landed: the walk to `escape[^1]` had taken her from 16 back to 11 from it. (c) Three misses, then low.
   (d) Under `--plan` the bot's input is `NoInput`, which refuses every send, made in one place (`InputTo`) for the bot
   and the title and character-selection steps; since `--plan` provably sends nothing, it is also exempt from the
   mutex now (its own `behaviour:` commit), which is what let it run beside the live bot. (e) `D2_TELERANGE` taken out of
   the exemptions; the ones left only read, and beside a bot they install no hook either (g, below). (f) The pick is a `SkillId?`, null when nothing fits, so the choice goes on
   to the strongest ready skill (Fire Bolt when only its mana is left, at a pack), else the left skill; `ClassCombat.txt`
   changed in the 171 targets of the "no mana" moments (AttackSkill, melees False to left, melees True) and nowhere
   else. *Verified:* build with no warning, the filtered tests green (656 and 25). The cases where the live game could
   not show them: (c) runs only without the input hook, which the bot never plays without, so `AimHeightTests` holds it
   (4, 4, 4, 0 hover probes over four attacks; 4, 0, 0, 0 on the old code); (d) `SampleBot --plan` beside the running
   bot printed the plan and exited 0 with nothing refused; (e) `D2_TELERANGE=1` beside it now stops at "Another
   SampleBot is running"; (f) with her mana gone she leaves for town (the survival rule, run2254 02:34:30) before a
   burst, so the golden file shows it, and the run's low-mana fights (mana 20 to 54) chose Fire Bolt. (b) live in
   run2254 (02:31:33, a Council member at 6.1: teleported to 16.1 from it, no walk back; screenshot
   `0044-023133-Travincal.jpg`) and run2218. The run's Idle and Slow lines are of the kinds the baseline lists (the
   waypoint loads, the Council and Pit fights, "picking up on the way" timing a selling trip); no new kind.
   *Seen in the live checks, and fixed (the review of stage 6 found the first three; each a `behaviour:` commit, with
   its evidence):* (g) fix (e) stopped short: every look still exempt from the mutex installed the input hook, which
   found the running bot's page and released it (its aim and Shift written off mid-play), and released it again on
   exit; beside a bot such a look now installs no hook and its input refuses every send, as under `--plan` (live:
   `D2_STATS=1` beside the bot printed the stats, exit 0, no "Input hook" line, and the bot played on). (h) A hit
   noted on one walk was answered on a later one: set while teleporting in the Pit it survived the game she left, and
   she "fought back" at full life in the Rogue Encampment (run2254 02:42:38); the flag is cleared when an outermost walk
   starts. (i) The mercenary was not resurrected (run2107, run2254: Kashya's menu said "You do not have enough gold for
   that", 22,680 for him at level 55 against her 10,254): the farm aimed at 12,000 or the last price seen, which was
   never learnt (the game draws on the stash, so the carried gold read "for 0 gold"); it now aims at what a
   resurrection can cost at most, the game's min(int(level²/2) × 15, 50,000) at her level (9,180 at 35, 9,720 at 36,
   10,830 at 38 and 22,680 at 55 in the logs match it), and 1,000 more (run2403 onwards: "to 24.520"). (j) A quest the
   town chores put first was not done first: they asked for gold farming, and Khalim's Will, picked before them, ran
   all the same (run2254 02:30, run2403 03:04, a death at the Council each time); the next quest is looked for again
   after the chores, and the one they put first starts without a second round of them (run2471: "Gold farming first"
   at 03:19:30, the farm at 03:20:00). (k) An escape hop (fire, lightning, a curse, a boss within 7, Diablo's beam) may
   spend the Teleport reserve: in run2254 it refused the hop away from a Council member three times ("No Teleport: not
   the mana for it (42)"), she walked, and died; stepping back in a fight keeps it. (l) Repairs she could not pay for:
   Charsi's "Repair all equipment: 2030" against 1,809 gold failed at every visit, twice a visit, and a broken armour
   took her out of the Pit for it twice in three minutes (run2488, run2524); no repair is tried again with no more gold
   than at the last failure, and no trip out of gold farming is made for one (run2554: one try a visit, "gold 1.809",
   then "1.989" after a round). (Leaving the Pit at 33% with 17 monsters about, run2254 02:41:20, is the survival rule
   doing its work, not a fault.) *Verified:* build with no warning, the filtered tests green (656 and 25), the bot
   playing after the last swap. *Open, with why they could not be closed here:* (1) the ~1 s "Slow attack start" lines
   (run1807 three, run1904 seven, run2040 one, run2218 two; 842 to 1,091 ms) did not come back in any run of this
   stage's builds (run2254's 105 kills, and the runs after it), so their cause cannot be read yet; the line says the
   collector's pauses and now the time of each part of the choice, and the code they run has no wait in it, so the
   next one names the part. (2) The Travincal deaths keep one cause: Teleport casts that do not move her (41 in the
   logs; 34 show her in mode 1 the whole time, the cast never begun, 4 in 10 then 1, 3 in 4 (hit) then 1), so the
   game takes no cast and the reason is not in the log yet; stage 28's planner takes it with the movement it owns.
   (Seen in the live checks besides, outside this stage's code: a second, stale supervisor runs the main checkout's bot
   and races this one after each swap.)

**Phase B: projects and facts**

7. **New projects, empty.** Create `D2Dotnet.Automation`, `D2Dotnet.Automation.Windows` and
   `D2Dotnet.Extensions.DependencyInjection` beside `src/D2Dotnet`, with PublicApiAnalyzers
   (`PublicAPI.Shipped.txt`/`Unshipped.txt`), documentation files and `IsPackable`. SampleBot references them.
   Rewrite `docs/design.md` decision 1 and its layout block.
   *Working:* nothing moves. *Verify:* `dotnet build D2Dotnet.slnx`; `PackageTests` green; `dotnet pack` makes three
   empty preview packages.
   *Done:* each project has its `PublicAPI.Shipped.txt`/`Unshipped.txt` (both `#nullable enable`; a public type
   added to one fails its build with RS0016, tried and reverted), `IsPackable`, version `0.1.0-preview`, and the
   documentation file from `Directory.Build.props`. The Microsoft.Extensions packages are 10.0.16, as the SampleBot's
   .NET 10. `PackageTests` gains a theory per package: beside `src/D2Dotnet`, packable as a preview, its public API
   tracked, and only the dependencies section 3.1 gives it (none references Microsoft.Extensions.Hosting). `dotnet
   pack` of each makes `D2Dotnet.Automation`, `D2Dotnet.Automation.Windows` and
   `D2Dotnet.Extensions.DependencyInjection` `0.1.0-preview`, each an empty assembly and its XML file, depending on
   `D2Dotnet` and the packages of section 3.1 (the analyzers stay private).
   *Problems its live check showed* (the stage moves nothing; the bot was swapped to its build and watched), each fixed
   at its root in its own `behaviour:` commit: (a) after a death and a new game, `GameReader` found no main player
   ("The new game did not start", then "Not in a game" at every start, while the screenshots showed her in town): the
   main player flag at the inventory's `+0x70` is a pointer, it was `0x2BCADD40000`, and d2go's 16-bit read of it was
   0; it is read as 8 bytes now (`PlayerTests`, `docs/memory.md`). (b) Started again in the field (by the swap, in the
   Pit), the bot skipped the town chores and went to Khalim's Will with no mercenary, and died at the High Council; a
   run that starts out of town now goes to town first: by town portal, else (no tome or scroll, or a portal that does
   not take her) said in the log and by the act's way (a waypoint, the walk, else a new game), and the start counts as
   checked only once she is in town. (c) Started again in the Tower Cellar after a run stopped mid-fight (run2600), no
   click on a unit took (every portal, the warp up) for two minutes: the stopped run had left the left button down in
   the game, which then keeps its hovered unit; one button up sent beside the bot and she was through at once. The bot
   now lets go of both buttons and Shift at its start; a swap with a button down left in the game on purpose (run2604,
   the Black Marsh) took her home through the portal at the first click. Still open, as in stage 1: the 30 s and more
   "across a load" at the waypoints (stages 22 and 37) and the Teleport casts at the Council that do not move her
   (stage 28); and, seen in runs 2601 to 2603, walks to Ormus and Akara that stall where the NPC stands.

8. **One distance, one town test.** Replace `Bot.Distance` with `Point.DistanceTo` (about 200 sites, mechanical) and
   `Healers.ContainsKey(area)` with `area.IsTown()` (24 sites).
   *Working:* a test proves both distances agree to 1e-9 over the recorded points. *Verify:* golden tests green; a
   live run through a town and a fight.
   *Done:* `DistanceAndTownTests` came first: `Bot.Distance`'s formula (kept in the test verbatim) against
   `Point.DistanceTo` over every pair of points of each recorded moment (hers, monsters, corpses, objects, players,
   ground items, missiles, warps), and far apart, to 1e-9; and `Bot.Healers.ContainsKey(area) == area.IsTown()` over
   every `AreaId`. Then the 241 `Distance(a, b)` sites became `a.DistanceTo(b)` (a script; no operand needed
   parentheses) and `Bot.Distance` was deleted rather than left as a forwarder, nothing calling it; the 21
   `Healers.ContainsKey` sites (one a method group, `First(Areas.IsTown)`) became `IsTown()`. `Bot.Healers` stays for
   the healer each town has (the heal in `Bot.Survival`) until stage 9 merges it into `TownNpcs`. The golden tests
   ran (the game installed, none skipped) and are unchanged. Live: run2605 on the build went to town (Akara, Cain,
   the stash, Kashya, Charsi, potions bought) and gold farmed in the Pit with its fights and kills; its Idle lines are
   the kinds and rate of run2604's on the stage 7 build (about 35 a minute, the same town walks, hops and fights).
   *Problems its live check showed*, each fixed in its own `behaviour:` commit: (a) the panel's step said "Fighting
   Devilkin Shaman 284": three of the panel's regexes held a backspace character where `\b` was meant (written so in
   the commit that added them), so none ever matched (the "at Point" drop, the 4+ digit id drop, a name's trailing
   number), and an offline game's ids are short (it numbers units from 1) anyway: the fought unit's id now has its
   own rule, and "walking to Point {...}" reads "Walking to a spot" (it read "Walking a spot"). (b) The panel's last
   events said "Killed DarkStalker": they name the game's things as words now. `OverlayStepTests` holds both; run2607
   showed "Fighting Dark Archer" and "Killed Dark Stalker". (c) Review: (b)'s rule for a name's trailing number
   ("Meshif2") also took the floor from every area name with one ("Walking to the way into Tower Cellar Level",
   "Pit Level", as run2607's panel showed): a name that is an `AreaId` now keeps its number, in the step and the
   events; `OverlayStepTests` holds it. (d) Review: run2607, started by a swap that stopped the bot while it chose the
   difficulty of a new game, could not walk in the Rogue Encampment for 40 s (mode 5, "walk stalled" with nothing in
   the way, three tries, then a new game), as run2603 by Ormus and run2602 before it. A stall now logs what the game
   makes of the input (its reads of the cursor and keys through the hook, the hovered unit, a peek at a town NPC near
   her, the move key, the window). Run2609, started by a swap that stopped one walking to the Bank, stood the same way:
   the game read the cursor all along (about 30 a second) but hovered nothing, even with the aim on Akara; one left
   button up sent into the client at 600,400 and she walked at once. The stopped run had left the left button held,
   and the stage 7 release at the start did not let go of it: it sent the ups at the screen's corner (no aim yet), far
   outside the client, and the game ignored them. The release now goes at the middle of the client, the cursor told
   there too. Proven by a swap with a left button left held on purpose (run2610): the first portal click took and her
   walks in the Rogue Encampment went with no stall.

9. **TownNpcs.** Create `D2Dotnet.Data.TownNpcs` (healer, smith, potions, scrolls, keys, hireling, Cain, gambler and
   quest givers per town; `NpcTown(MonsterId)`), merging `Bot.NpcTowns` (3053), `Bot.Healers` (4191),
   `TownChores.Cains` (887), `RewardsQuest.Givers` and the vendor switches in TownChores and Shop. The old tables
   forward to it.
   *Working:* forwarders. *Verify:* a test that the merged table equals each old table on its keys; a live town
   visit in Acts 1 and 2.
   *Done:* `TownNpcs` holds one `TownNpcSet` per town (healer, smith, `Buyer` (who she sells to: the smith, but Ormus
   and Jamella), potions, scrolls, keys, hireling, Cain, gambler, `GearShops`, `Residents`, with its act), `Of(town)`,
   `NpcTown(npc)` (from the residents: Cain and Tyrael are in none), `DeckardCains`, and `RewardGivers` (an ordered
   dictionary: `RewardsQuest` collects the rewards in its key order) with `RewardsGivenIn(town)`. `TownNpcsTests`
   came first, the old tables and switches kept in it verbatim (the Cain switch with its quest as a parameter), each
   compared on every `AreaId` (out of town too, where the switches' defaults answer: Larzuk, Akara), every
   `MonsterId`, every `QuestId` in order. Then the old tables became forwarders: `Bot.NpcTowns` and `Bot.Healers` are
   built from it, `RewardsQuest.Givers` copies it, `Shop.PotionVendor/ScrollVendor/KeyVendor` read it with the old
   defaults, and in `TownChores` the instance switches call static forwarders (`SmithIn`, `BuyerIn`, `GearVendorsIn`,
   `CainIn`) that the test reaches; the repair's own copy of the smith switch calls `Smith()`. The gambler is new data
   (Gheed, Elzix, Alkor, Jamella, Anya as `Drehya`); nothing reads it yet. Live (the character is in Nightmare Act 3,
   so Act 1 is her farming town and Act 2 is reached by the base hunt): run2611 on the build did the Act 1 visit
   (Deckard Cain identified, Charsi as smith and buyer, Akara for potions) and its base hunt took the waypoints to Lut
   Gholein (Fara, Drognan, Elzix's shops opened, trail 0082-060631) and Kurast Docks (Hratli, Ormus, Asheara), then
   back. *Problems its live check showed*, each fixed in its own `behaviour:` commit: (a) Asheara's shop, her
   mercenary dead, never opened: the game puts "Resurrect Alhizeer: 22680" above Hire, so Trade is the fourth row
   (trail 0111-060755); the row now follows from the town's hireling and whether a mercenary lives (`ShopMenuTests`).
   Run2612's hunt opened her shop at the first pick, the mercenary still dead (trail 0480-063323). (b) The repair
   failed for want of gold ("You do not have enough gold for that", 1,809) and the sale right after brought 15,115,
   with no second try (the repairs come before the sale, where her gold comes from): a repair that failed for gold is
   tried again after the sale when it brought more; in run2612 it tried at once (2,398 after the sale, still short)
   and, at the next visit, "Repaired at Charsi" after a 35,846 sale. (c) The same for the mercenary: "Could not
   resurrect the mercenary at Kashya (gold 9513)", 35,846 from the sale 14 s later, and with 42,279 gold she went to
   Travincal's High Council with no mercenary, the ten minutes of no hiring not over; a resurrection that failed for
   gold is tried again after the sale. Run2613 (a new process, so no ten minutes) resurrected him at Asheara at once
   (her menu's "Resurrect" row, trail 0038-063807), but logged "for 0 gold" (the gold goes a moment after he stands
   there; 22,680 by the panel): (d) the line waits for the gold. Run2614 plays (gold farming for the next
   resurrection: the mercenary died again in Travincal). *The review's fixes*: the tries after the sale in (b) and (c)
   were measured against the gold at the failure, not the cost, and cleared the locks: run2612 also tried the repair
   at 06:19:32 (2,630 gold) after 88 gold from a key, with a walk to the smith, which this text left out. (b') The
   repair's cost is not known (no formula found; the game's tooltip is not read), so no gold measures a later try:
   the try after the sale is gone, and a repair that fails with loot to sell now sells it to the smith in his open
   shop (every smith buys) and tries once more there, no walk, the lock kept on a second failure (2a1f7ed; not yet
   seen live: her gold was ample in the runs after). (c') The mercenary's after-sale try waits for the resurrection's
   top price (`ResurrectionCostAtMost`, above any hire's), follows both ways of going without for want of gold in the
   visit (the "too little for any" path returned before it was ever reached), and its mark lives only for the visit
   (4f8b85f). Run2615 proves it and (d): "Could not resurrect the mercenary at Kashya (gold 20251)", the sale at
   Charsi (33,034), then "Resurrected the mercenary at Kashya, with its gear, for 22680 gold" (trail
   0360-070641, the why "brought back with the sale's gold"); earlier in the run, at 1,809 gold, the sale brought
   nothing near it and no try followed. (a') The Trade row followed an instant read of a living mercenary, so a living
   one not read yet, or none ever hired, picked Cancel first: it now follows what the bot knows of his death
   (`TownChores.MercenaryDead`, kept from his death in the field, the visit's settled look for him and the
   resurrection's outcome), and the monsters are read only for a hireling (92133f5). Run2615's base hunt opened
   Asheara's shop at the first pick with him alive (Talk, Hire, Trade, Cancel: trail 0425-070948 and 0426-070951).
   Still open, seen and not of this stage: each swap
   left her standing in the Pit while the build ran, and she died there twice (runs 2611 and 2612 start "Dead at the
   start"); the town's look over the shops keeps its idle stretches (7 to 18 s in a shop, as in the runs before).

10. **ItemGrid.** Create `D2Dotnet.Game.ItemGrid` (immutable occupancy, `Fits`, `FreePlace`, `FreeCells`), merging
    `Bot.SwapPlace/MakeRoomFor` (1622, 1673), `TownChores.FitsAt/Fits/FitsKeepingReserve/FreeCellsOf` (329-427),
    `InventoryPanel.FreePlace` (1601) and `StashPanel.FreePlace` (333).
    *Working:* golden tests over recorded inventories and stashes prove the same placements, tie-breaking included.
    *Verify:* a live town visit with selling, stashing and the cube.
    *Done:* `D2Dotnet.Game.ItemGrid`, immutable: `FitsAt`, `Places` and `FreePlace` in a `GridScan` order (by row for the
    inventory, by column for the stash), `Fits`, `FitsKeeping`, `FreeCells`, `Positions`, `Covering`, `Occupy` and `Without`.
    The golden tests came first (daddd2a, and 76f750b for the cube): every recorded inventory and stash, and thinned copies of
    them, with an item of each size, tie-breaking included. Then the old members forwarded to it (ed69de0), `Bot.SwapPlace`'s
    and `MakeRoomFor`'s place loops too, and the Horadric Cube packs a recipe's inputs with one of 3 by 4 (7d0e742);
    `HoradricCube.FreeCell` and its bool grid are gone. The placements are the same.
    Deferred live check: a `--trail` run with a town visit that sells, stashes and uses the cube; each item goes where the
    baseline put it, with no "does not fit" line and no new Idle or Slow line.

11. **Pure facts.** Into D2Dotnet: `CubeRecipes` (RuneUpgrades.cs:14-63 plus the staff, Khalim's Will and
    rejuvenation recipes; tested against cubemain.txt), `MonsterTraits`/`MonsterMod` (ShocksWhenHit),
    `QuestStatus.IsGoalMet` (Act3.GoalMet), `MapGrid.LargestRegion/ReachableFrom` (Bot.cs:812-882),
    `MapLevel.FindPreset`, the `Inventory` extensions (`KeyCount`, `TownPortalCharges`, `LowestDurability`), and
    `IsPet` with the Warlock's summons.
    *Working:* old members forward. *Verify:* unit tests; a live run of the Act 2 cube quests.
    *Done:* `D2Dotnet.Data.CubeRecipes` holds `RuneUpgrades`' upgrades verbatim (`CubeUpgrade(Main, Gem, Output)`,
    `Upgrades` in the old order, `IsGem`), `HoradricStaff`, `KhalimsWill` (the quest's inputs in their order) and the
    rejuvenations (`RejuvenationFrom(gem)`: chipped a rejuvenation, standard a full one; `Rejuvenation(healing, mana,
    gem)`); `CubeRecipesTests` find each in cubemain.txt (libd2's, with d2go's item codes shifted past the Warlock's 15
    new items). `RuneUpgrades.Recipes/IsGem` forward, and `TransmuteWillQuest` and `Shop.CubeRejuvenations` take their
    recipes from it; the Horadric Staff quest still puts its two items in by hand (`HoradricStaff` is data for the
    later `CubePanel`). `D2Dotnet.Game.MonsterMod` (monumod.txt by id, checked against it) and `MonsterTraits`
    (`HasMod`, `ShocksWhenHit`); `Bot.ShocksWhenHit` forwards, `DrainsMana`'s and `IsDeadly`'s ids name the enum.
    `QuestStatus.IsGoalMet` replaced `Act3.GoalMet`'s rule and its four copies (ClearAreaQuest, the Seven Tombs,
    `Shop.Thawings`, `Shop.BossAhead`). `MapGrid.LargestRegion/ReachableFrom` (Bot.MainRegion's flood fill, which keeps
    its cache and passes the level's bounds) and `MapLevel.FindPreset(ObjectId/MonsterId)` (`PresetPosition`,
    `PresetMonster`). `InventoryExtensions.KeyCount/TownPortalCharges/LowestDurability` (the last over one read of the
    inventory; the old member read it twice). Each old rule is kept verbatim in a test and compared: every quest status,
    every monster class with modifiers, 200 random levels, and every recorded moment (`PureFactsGoldenTests`). `IsPet`
    gained the Warlock's demons in its own `behaviour:` commit, the rows proved from the installed game's skills.txt
    (`WarlockSummonsTests`). Built and unit-tested only, as this run asked; no live run yet.
    Deferred live check: a `--trail` run of the Act 2 cube quests (the Horadric Staff) and of a cube use through
    `CubeRecipes` (Khalim's Will in Act 3, or a rejuvenation or a rune upgrade at a town visit with a full stash): the
    log names the same inputs and output as before and the item comes out; the travel over a seam into a level's main
    part (`LargestRegion`), the preset walks (the Horadric Orifice, a boss's preset) and the keys, portals and
    durability counts (a repair trip, a key bought) behave as in the baseline, with no new Idle or Slow line.

12. **SkillTraits and RunewordCatalog.** `SkillTraits` from skills.txt and missiles.txt (element, area, pierce,
    missile, owner skill); `RunewordCatalog` (OwnedRunes, Makeable, Fits, Simulate: Runewords.cs:70-137) and
    `TreasureClassOdds` (the Countess odds, 218-302).
    *Working:* Combat.cs keeps its own tables in this stage. *Verify:* `SkillTraitsTests` prove equality with
    `Elements`/`PassOver`/`AreaSkills` for the Sorceress's skills; the runeword golden tests stay green.
    *Done:* `D2Dotnet.Data.SkillTraits` (`GameDatabase.SkillTraits`) gives each skill of skills.txt a `SkillTrait`:
    its `Element` and `Resistance` (`EType`), its server `Missiles` (`srvmissile`, `srvmissilea` to `c`), `Pierces`
    (one of its missiles does not die on a hit, `CollideKill` unset, or jumps: `pSrvHitFunc` 12, the chain's) and
    `Area` (one makes sub-missiles, `SubMissile1-3`/`HitSubMissile1-4`, explodes, `pSrvHitFunc` 1, or jumps), and
    `OwnersOf(missile)`: the skills whose missile tree (sub-missiles and explosions) makes it, or missiles.txt's `Skill`
    names (Meteor owns `meteorfire`, which names no skill). The plan's "radius in `sHitPar1`" did not hold: D2R's
    Fire Ball has 0 there ("if 0, use the skill's calc"), so any explosion counts. A Glacial Spike's freezing burst
    (`pSrvHitFunc` 13) is not counted as area, as Combat's table has it. `SkillTraitsTests` (installed game) read
    Combat's `Elements`, `PassOver`, `AreaSkills` and `AttackSkills` by reflection and prove equality for every
    Sorceress attack skill, and that each of `Bot.OwnFire`'s missiles is made by a Sorceress skill; the library's own
    `SkillTraitsTests` check the same on libd2's classic tables and the rules on a hand-made table. Combat.cs and
    `OwnFire` keep their tables (they switch in Phase F). `D2Dotnet.Data.RunewordCatalog` (`GameDatabase.RunewordCatalog`):
    `IsRune`, `OwnedRunes`, `Makeable`, `Fits` (the socket count from a delegate, asked only once quality and type allow,
    so the bot's remembered counts and their file stay as before) and `Simulate` (the old `Made`, the gems' column as a
    `GemSlot` the bot picks from its slot); `Runewords.OwnedRunes/Makeable/Fits/Made` and `ItemRules.IsRune` forward.
    `D2Dotnet.Data.TreasureClassOdds` (`GameDatabase.TreasureClassOdds`): `Chances(treasureClass)` and
    `CountessChance(rune, difficulty)`, the old body verbatim, cached per class; `Runewords.CountessChance` forwards
    (`CountessTarget` stays: it weighs gear). `TreasureClassOddsGoldenTests` keep the old code and compare every rune at
    every difficulty, `RunewordCatalogTests` check the catalog on the installed game, and `Runewords_decisions` stays
    green. Built and unit-tested only, as this run asked; no live run yet.
    Deferred live check: a `--trail` town visit with runes owned (`LogMakeable`'s line lists the same runewords as
    before, a base kept and a runeword made if one is due, `Runeword: ... is made.`), a fight where she uses Meteor,
    Blizzard and Frozen Orb as before (Combat still on its own tables), and, at the Countess runs, the
    same "Countess rune chances per run" and target as the baseline (also read-only with `D2_RUNEWORDS=1`); no new Idle or Slow line.

13. **Persistence.** `IPersistentStore`, `StoreKey`, `JsonFileStore` and the typed stores in
    `D2Dotnet.Automation.Persistence`. Each of the ~12 ad hoc file sites calls an adapter that reads and writes the
    **same path and format**. `OffsetCache` becomes `IGameOffsetsStore` + `GameOffsets.LoadOrScan` in D2Dotnet;
    `GameReader.ScanNext` stops being static.
    *Working:* no learned data is lost. *Verify:* a test reads a copy of today's files; a live cold start reuses the
    cached offsets and waypoints.
    *Done:* `D2Dotnet.Automation.Persistence` holds `IPersistentStore` (`Get`, `Set`, and `Remove`, which the corpse
    marker needed), `StoreKey` (a name and a `StoreScope`: Process, **Difficulty**, Character, CharacterDifficulty;
    the Difficulty scope was added for Akara's respec marker, one per difficulty whatever the character, as today;
    its `FileStem` is the file name the bot's files always had: `name[-character][-difficulty unless Normal]`),
    `JsonFileStore` (one JSON file per key, written to a temporary file and moved over, thread-safe; its types come
    from an `IJsonTypeInfoResolver`, a source-generated context, so the library stays AOT safe; no file uses it yet)
    and `DataFolder` (`%LOCALAPPDATA%\D2Dotnet` or `D2DOTNET_DATA`; `BotFiles.Folder` forwards to
    `DataFolder.DefaultPath()`). The eleven file sites call typed stores that read and write the same paths and
    formats: `IWaypointStore` (`waypoints-<character>[-<difficulty>].txt`), `ILearnedClickStore` (`click-points.txt`
    and `trade-heights.txt`, seeded with Akara's 166, a lock, write-through), `ISocketCountStore`
    (`known-sockets.txt`), `ICorpseStore` (`corpse-pending.txt`, `gear.txt`; still one for the bot, not per
    character: that fix is its own `behaviour:` commit, section 8.2), `IChosenDifficultyStore` (`difficulty.txt`),
    `IUiCalibrationStore` (`ui-<w>x<h>.txt`), `IQuestProgressStore` (`cairn-stones-...txt`, `respec-used[-d].txt`),
    `IAreaDifficultyStore` (`too-hard-to-level.txt`) and `GameOffsetsFileStore : IGameOffsetsStore`
    (`offsets\<build>.txt`). Each keeps the old site's error handling (which writes ignore an `IOException`, which
    let it through). Until the composition root (stage 14) they are read-only static properties of the SampleBot's
    `BotStores` (the folder declared first). `OffsetCache` is gone: `IGameOffsetsStore` and
    `GameOffsets.LoadOrScan(process, store)` are in D2Dotnet (`D2Dotnet.Memory`). `GameReader.ScanNext` is no longer
    a static: it is a parameter of `ScanUnitTables(tables, next = DefaultScanNext)` (D2Dotnet has no `Tools`
    namespace; the diagnostic's only caller, `D2_NEAR` with `D2_SCANNEXT`, passes it). Found on the way and fixed
    first as its own commit (`behaviour:`): `Shop.TradeHeights` was declared before `HeightsFile`, so its loader read
    a null path and no learned Trade height was ever read back (Asheara=142 in `trade-heights.txt`, rescanned every
    run). `PersistentStoresTests` copy `Persistence/data` (files in today's formats) and check each store's reads
    against the old reading code, kept verbatim, and its writes byte for byte against the old writes; the golden
    tests (which read `known-sockets.txt` through the store now) stay green. Built and unit-tested only, as this run
    asked; no live run yet.
    Deferred live check: a cold start of the bot reuses the cached offsets (no "scan" delay, the same offsets file
    `offsets\<build>.txt`, not rewritten) and the waypoints of `waypoints-<character>[-<difficulty>].txt` (no walk to
    a waypoint she has); a shop at Asheara opens Trade at the learned height 142 at the first try (the `behaviour:`
    fix: no rescan from 130); a waypoint taken writes the file with the same lines; the corpse marker, the respec and
    Cairn Stones markers and `too-hard-to-level.txt` are read as before (no respec redone, the stones not reopened);
    no new Idle or Slow line.

**Phase C: plumbing that removes statics, behaviour unchanged**

14. **Composition root, reporter, input stats.** Program.cs builds a `ServiceCollection`; `Bot`, `GameReader`,
    `GameWindow`, the input, and the new `ActivityReporter`, `InputStats` and `AutomationEventBus` are singletons.
    The static `Bot.Step/Why/Because/Where/Log/InputCount/LastInputAt` become forwarders to them.
    *Working:* every call site unchanged. *Verify:* the watchdog, hang probe and idle log still fire (provoke a hang
    with a debug flag); the overlay still shows the step.
    *Done:* `D2Dotnet.Automation.Diagnostics` holds `IActivityReporter`/`ActivityReporter` (Step and Where volatile,
    the reasons a stack under their own lock, `Why` as before; also `LastLogAt` and `Logged()`, the old `_lastLog`,
    from a `TimeProvider`), `InputStats` (`Record()`, `Count`, `LastAt`: Interlocked, from a `TimeProvider`) and
    `IAutomationEvents`/`AutomationEventBus` (handlers per event type, copied on change, called on the publisher's
    thread), with the first event, `LogWritten`. `D2Dotnet.Extensions.DependencyInjection` has `AddD2Automation()`,
    which adds with `TryAdd` the clock, those three and the stage-13 stores (over `DataFolder.DefaultPath()`). In the
    SampleBot, `BotDiagnostics` holds the three instances; `Bot.Step`, `Why`, `Because`, `Where`, `_lastLog`,
    `InputCount` and `LastInputAt` forward to them, and `Bot.Log` notes the time on the reporter and publishes
    `LogWritten`, which the overlay takes (Program.cs subscribes `Overlay.Add`, the screenshot lines left out as
    before). Program.cs builds a `ServiceCollection` at the start (the install, its database and map generator, the
    `BotDiagnostics` and `BotStores` instances, then `AddD2Automation`) and, once the game is entered, adds the process,
    the reader, the `GameWindow`, the `IGameInput` (the recorder's decorator around it under `--record`), `Bot` and
    `QuestRunner` as singletons and builds the provider (`ValidateScopes`, `ValidateOnBuild`); the main bot is resolved
    from it. Two departures from the text, and why: the process and the reader are registered as the instances made
    where they always were (the offsets, the hook and the recorder need them before any game is entered, and the
    provider's disposal would otherwise change when the process handle closes); and the short-lived bots of the title
    screen and the character selection (each with a window of its own, made before the game) stay outside the
    container. `GameInput.cs` calls `BotDiagnostics.Inputs.Record()` instead of `Bot.InputCount++` and the
    `LastInputAt` write, the only call site changed (a counter can no longer be written from outside). A debug flag,
    `D2_HANG=<seconds>`, makes the bot stand silent that long before it plays, for the live check. `DiagnosticsTests`
    pin the reporter's reasons, the clock's times, the counts (also from many threads), the bus, the forwarders and
    `AddD2Automation`'s `TryAdd`. Built and unit-tested only, as this run asked; no live run yet.
    Deferred live check: with `D2_HANG=60` out of town among monsters, the log shows the hang probe line after about 5 s
    (no input, monsters within 12, with `Where` and the step "a hang provoked for 60 s (D2_HANG)"), the watchdog's
    "Watchdog: nothing logged and no move for 45 s; the step is: ..." with its screenshot, and an Idle line when she
    moves again with its input count; without the flag, the overlay's panel shows the step and the why as before and its
    recent lines and events (a kill, a quest done) still appear; `--record` still records the input; no new Idle or
    Slow line against the baseline.

15. **IGameClock.** `GameClock` on `TimeProvider` with `Sleep`, `DelayAsync` and `UntilAsync`, each measured and
    logging Idle/Slow with its reason. Replace every `Thread.Sleep(n)` in SampleBot (248 sites, mechanical) with
    `Clock.Sleep(TimeSpan.FromMilliseconds(n), "<method>")`, then ban `Thread.Sleep` and a bare `Task.Delay`. The
    heartbeat at waits stays **off**.
    *Working:* `Sleep` is the same wait. *Verify:* a FakeTimeProvider test; a live Act 1 run whose Idle/Slow lines
    match the baseline (they now name their reason).
    *Done:* `D2Dotnet.Automation.World` holds `IGameClock`, `GameClock` and `ClockWait`. On `TimeProvider.System`,
    `Sleep` without a token that can be cancelled is `Thread.Sleep(duration)` itself (the SampleBot sets the timer
    period to 1 ms, so it is the same wait, also its exception for a negative duration, which `TimedTeleport`'s
    `ready - DateTime.UtcNow` keeps); with such a token it waits on the token's handle; on any other provider it waits
    on that provider's timer. `DelayAsync` is `Task.Delay` with the clock's `TimeProvider`. `UntilAsync` takes a
    `Func<bool>` checked at once and every `PollInterval` (25 ms) for now, as `IGameState` and its generations come at
    stage 16, which adds the overload the section 5.1 interface names; nothing calls it yet. Each wait is noted for its
    thread while it runs (`WaitOn(managedThreadId)`) and measured when it ends, logged through `ILogger<GameClock>`
    (`[LoggerMessage]`): a wait asked for 200 ms or more is "Idle: a wait of N ms in Why." at Debug, a wait that
    overran what it asked by over 200 ms is "Slow: the wait in Why took N ms (M ms asked)." at Information,
    `UntilAsync` logs "Slow: waiting for Why took N ms." over 200 ms and "... gave up after N ms." on its timeout. Why
    the deliberate waits are Debug and the idle log names them instead: logging every wait of 200 ms or more as its own
    line would add dozens of lines a minute that the baseline does not have, and the plan asks for the same Idle/Slow
    lines, now with their reason; so the SampleBot's idle log (started on the bot's thread, which it now remembers) adds
    the clock's waits it saw on that thread during the stretch, counted by reason and length, the three most frequent
    named: "Idle 640 ms: stopped ... (waits: Shop.ChooseOption, 300 ms; TalkTo, 50 ms x4) [3 inputs in it ...]".
    The SampleBot's 250 `Thread.Sleep(n)` sites (the 248 counted, two more since) are now
    `Clock.Sleep(TimeSpan.FromMilliseconds(n), "Method")` (a TimeSpan argument kept as it was), rewritten by a Roslyn
    pass over the syntax tree, the reason the enclosing method or local function, `Type.Method` outside `Bot`, `Main`
    for Program.cs's top-level statements. `Clock` is `BotClock.Clock` (a `global using static`), a `GameClock` on the
    system's time whose `ILogger` is `BotLogger<T>`, which writes Information and up to `Bot.Log`; the composition root
    registers it as `GameClock` and `IGameClock`, and `AddD2Automation` adds one with `TryAdd` (on the registered
    `TimeProvider`, with `ILogger<GameClock>` when one is registered). `BannedSymbols.Waits.txt` bans `Thread.Sleep`
    and the four `Task.Delay` overloads without a `TimeProvider` (RS0030, an error) in the SampleBot and the automation
    projects, not in the core library (the launcher's wait) nor the tests; the clock's own `Thread.Sleep` is the one
    suppressed. The heartbeat at waits stays off. `GameClockTests` (FakeTimeProvider: a sleep lasts what was asked,
    is shown on its thread meanwhile, the Idle and Slow lines, cancellation on both clocks, the negative duration,
    `DelayAsync`, `UntilAsync` met, slow and timed out, the idle log's naming of the waits, the composition root's
    clock shared with `AddD2Automation`) and `OneWaitPrimitiveTests` (no `Thread.Sleep` or bare `Task.Delay` in the
    sources, the ban file's entries) pin it. Built and unit-tested only, as this run asked; no live run yet.
    Deferred live check: a `--trail` Act 1 run plays as before (no new stall, no exception from a wait); its Idle lines
    are those of the baseline in number and length, each now ending with "(waits: ...)" naming the clock's waits on the
    bot's thread (for example a Shop or TalkTo wait in town); any "Slow: the wait in ... took" line is a real overrun to
    look into (thread starvation), not a deliberate wait; the hover override still lands clicks (its 4 ms writes go
    through the clock); no new Idle or Slow stretch over 200 ms against the baseline.

16. **IGameState and IHeartbeat.** `CachedGameState` (a cache per generation; the generation is bumped by
    `InstrumentedGameInput` and by every clock wait) and `Heartbeat` with the guards `StopKeyGuard`, `DeathGuard`,
    `AreaArrivalGuard` and `StuckWatchdog`, cut from `Bot.Player()` (104-128) in order. `Bot.Player()` becomes
    `{ _heartbeat.Beat(); return _state.Player; }`. `Bot.Proof` call sites publish events; `ProofTrail` subscribes.
    *Working:* same reads, same reactions, same order. *Verify:* live: the End key, a death and respawn, the arrival
    screenshots in the trail, a stuck case.
    *Done:* `D2Dotnet.Automation.World` holds `IGameState`/`CachedGameState` (each part read through the reader's own
    public read, so a recording and a replay see the same reads, and cached as one immutable entry per generation),
    `GameStateGeneration` (one per process, Interlocked), `IHeartbeat`/`Heartbeat` (guards by `Order`, then as given;
    `Beat(HeartbeatContext)` lets the caller keep the player the guards checked), `IHeartbeatGuard`,
    `HeartbeatContext` (the player read once, by the first guard that asks), the guards `StopKeyGuard` (over an
    `IStopKey`), `DeathGuard` (`Suspended` while she is brought back to life), `AreaArrivalGuard` (`LastArea`,
    `ArrivedAt`) and `StuckWatchdog` (`StuckWatchdogOptions`: 25 subtiles, 5 minutes, the 30 s gap), and the
    interrupts `AutomationInterruptedException`, `AutomationStoppedException` and `CharacterDiedException`. The
    events `AreaEntered`, `CharacterDied`, `CharacterStuck` and `KeyMoment` join `LogWritten` in Diagnostics.
    `GameClock` takes the generation and moves it on as each wait ends (and at each poll of `UntilAsync`);
    `AddD2Automation` adds the generation and gives it to its clock. In the SampleBot, `BotClock.Generation` is the
    process's; `InstrumentedGameInput` (wrapped round every input `InputTo` makes) moves it on after each send;
    `BotHeartbeat` (one per `Bot`, made on first use) holds the state, the four guards and the `ProofTrail`;
    `Bot.Player()` is `State.Invalidate(); var beat = Heartbeat.NewContext(); Heartbeat.Beat(beat); return beat.Player;`.
    `Bot.Proof` publishes a `KeyMoment`; `ProofTrail` (the trail's folder, count, timer and `StartTrail`'s body,
    moved out of Bot.Diagnostics.cs) takes a screenshot on `KeyMoment`, `AreaEntered` ("arrived in ...") and
    `CharacterDied` ("died"), as `Player()` did; the bot logs a `CharacterStuck` with `Failure` before the stop.
    `BotStopped` and `Died` are now global aliases of `AutomationStoppedException` and `CharacterDiedException`, so
    every throw and catch compiles unchanged and catches what the guards throw. The SampleBot registers the
    generation, and the main bot's `IGameState` and `IHeartbeat`. Departures from the text, and why:
    `Player()` invalidates the state before its beat, so each call still reads afresh as it always did (callers read
    it again in loops with no wait or input between, and the golden tests change the replayed player between calls;
    caching across calls is a later `behaviour:` change, once the reads go through `IGameState`), and it returns the
    beat's player rather than `_state.Player` (another thread's clock wait can move the process's generation on between
    the beat and the return: the first full test run showed the second read); `IGameState.Quests` is the reader's
    `IReadOnlyDictionary<QuestId, QuestStatus>` (there is no `QuestLog` type), and `Player` throws an
    `AutomationStoppedException` ("Not in a game any more.") when no game runs, as `Player()` did; the `UntilAsync`
    over the state is the extension `GameStateWaits.UntilAsync(clock, state, done, ...)`, checked once a generation
    (the clock is one for the process, made before any game is read; the state is the game's); and the guards
    publish on a bus of each bot's own (`BotHeartbeat.Events`), not the process's, because the trail and the reaction
    to being stuck were each bot's and the bots of the title screen and the character selection stay alive beside
    the main one (on the process's bus, each would take the main bot's screenshots again); the game scope's bus of
    section 7.3 takes its place. `HeartbeatTests` pin the cache per generation, the clock's and the input's moves,
    `UntilAsync` over the state, the order and the one read of a beat, the End key before the read, the death (event
    then exception, suspended) and the arrival, and `StuckWatchdog` against `WatchForStuck` kept verbatim over 200
    random walks (gaps, steps away, area changes); `PlayerHeartbeatGoldenTests` check `Bot.Player()` over every
    recorded moment (the moment's player, one read a call, the area noted once), the death, no game, and `Proof`
    without a trail. Built and unit-tested only, as this run asked; no live run yet.
    Deferred live check: a `--trail` run in Act 1 plays as before; the trail holds an "arrived in <area>" screenshot at
    each new area and the key moments as before (quest start, boss found and killed), each file name carrying the
    area; holding End stops her with "End pressed." and exit code 1; a death (let her die, or provoke one) gives the
    "died" screenshot, "Died in ..." in the log, Esc on the death screen with no second death thrown while she comes
    back, and the corpse run; the "Moving (...) N s after arriving" lines still appear once an area; a stuck case
    (stand her in a corner for five minutes with a debug stand, or `D2_HANG=330` out of town) logs "Stuck: within 10
    tiles of ... (doing: ...)" with its screenshot and stops; `--record` still records the same reads (one
    `MainPlayer` read per `Player()` call); no new Idle or Slow line against the baseline.

**Phase D: input and steps**

17. **Input stack, verbatim.** Move `InputHook.cs` (same file name), `GameInput.cs`'s `BackgroundInput` (as
    `WindowMessageInput`), `HoverOverride.cs` (as `HoveredUnitOverride`), `Native.cs` (as `Interop`),
    `GameWindow.cs` and `InputCheck.cs` into `D2Dotnet.Automation.Windows`, and `IGameInput` into
    `D2Dotnet.Automation.Steps`. Namespaces and visibility only; `IGameInput.Hook` stays for now.
    *Working:* SampleBot uses the moved types. *Verify:* `NoRealInputTests` green; live, with the user on the mouse:
    a warp, an NPC, a chest, a waypoint destination, a shop buy and sell, the stash tabs, the cube, a skill bind.
    *Done.* `D2Dotnet.Automation.Steps` holds `IGameInput` and `NoInput` (from `GameInput.cs`) and
    `InstrumentedGameInput` (from stage 16); `D2Dotnet.Automation.Windows` holds `InputHook` (in `InputHook.cs`, the
    same file name), `WindowMessageInput` (was `BackgroundInput`), `HoveredUnitOverride` (was `HoverOverride`),
    `Interop` (was `Native`) and `GameWindow`, all public, the comments moved with the code. Departures from the text,
    and why: `IGameInput.Hook` stays, typed as a new `IInputHook` in `Steps` whose members are `InputHook`'s public ones
    unchanged (`Aim`, `Shift`, `WriteGame`, `Release`, `Blocked()`, `AimOn`, `Calls()`), since the OS-neutral project
    cannot name the Windows type; stage 19 narrows it to section 5.2's shape. What the moved code reached through the
    bot's statics is given to it: the clock (`IGameClock`, the wait names unchanged, so the idle log compares), the
    reporter for `Bot.Step` and the `InputStats` (`WindowMessageInput`), and an `ILogger` for `Bot.Log`
    (`InputHook.Install`, `WindowMessageInput`, `GameWindow.Of`), the lines in the same words through `[LoggerMessage]`
    at Information, which the SampleBot's `BotLogger` writes to `Bot.Log` as before; `GameWindow` gains `FromHandle`
    for the golden tests' hidden window (they reached the private constructor by reflection). The input counts stay
    in `WindowMessageInput.Borrowed`, where they were taken, rather than moving to `InstrumentedGameInput` (which would
    stop counting `LetGoOfHeld` and change what the hang probe and idle log see). `InputCheck.cs` stays in the
    SampleBot: it walks, travels and fights through `Bot` (`MoveTo`, `TravelTo`, `Enemies`, `Calibrate`), which the
    Windows layer may not call; it is one of the `D2_*`-style checks that move to `D2Dotnet.Tools` with the others.
    The two `GameWindow.ToScreen` overloads of three parameters keep their shape (RS0027 suppressed there, a 0.x
    preview). The SampleBot and the tests take `D2Dotnet.Automation.Steps` and `.Windows` as global usings.
    `InputStackTests` pin where each type lives, that the SampleBot keeps none of the old ones, that `InputHook.cs` is
    the one file of that name (the exemption of `NoRealInputTests`), `NoInput`'s refusals and the hook's forward
    through `InstrumentedGameInput`; `NoRealInputTests` and `LayeringTests` pass. Built and unit-tested only, as this
    run asked; no live run yet.
    Deferred live check: a `--trail` run with the user on the mouse the whole time (the pointer never moves, the game
    never takes the focus): "Input hook: installed in the game at 0x..." or "found from an earlier run" at the start;
    a warp taken, an NPC talked to, a chest opened, a waypoint destination chosen, a shop buy and sell, the stash tabs
    switched, the cube used, a skill bound ("Bound <skill> to slot N"); the hover override holds a monster for casts;
    no "The game did not take message" line; no new Idle or Slow line against the baseline (the waits keep their names).

18. **Memory targeting.** `ClickTargets.Interact` becomes `MemoryUnitTargeter : IUnitTargeter`; `ClickTargets.Click`'s
    screen search becomes `ScreenSearchTargeter`, registered only when no hook is installed. `ClickTargets.Learned`
    and `Shop.TradeHeights` become `ILearnedClickStore` (same files).
    *Working:* forwarders. *Verify:* the live click list of stage 17; a test asserts `ScreenSearchTargeter` cannot be
    resolved when a hook is present.
    *Done.* `D2Dotnet.Automation.Steps` holds `IUnitTargeter` (`Interact(UnitRef, MouseButton, aim)` and
    `Hold(UnitRef)`), `UnitRef` (type, id, position, and for the screen search the kind, the data point and where the
    search starts) and `MouseButton`. `D2Dotnet.Automation.Windows` holds `MemoryUnitTargeter` (`ClickTargets.Interact`
    verbatim: the record written in a loop, 40 ms, the aim, the click, 200 ms, the waits keeping their name
    `ClickTargets.Interact`; its `Hold` and `Override` are the `HoveredUnitOverride` that `Bot.Hover` now forwards to, so
    one override serves clicks and casts), `ScreenSearchTargeter` (`ClickTargets.Click`'s search verbatim, its three
    log lines in the same words through `[LoggerMessage]`; `Hold` holds nothing, as `Bot.Hover` was null without the
    hook) and `AddUnitTargeting(services, hook, playerPosition)`, which registers `MemoryUnitTargeter` and the
    `IInputHook` when a hook is given and `ScreenSearchTargeter` only when none is. `Program.cs` calls it with the
    hook and `Bot.Player()`'s position, and gives the bot the provider's `IUnitTargeter`; the bots made outside the
    provider (title screen, character selection) make theirs the same way (`Bot.Targeter`). `ClickTargets` keeps
    `Click` and `Interact` as forwarders (the `--record` "Target" line still written before the click).
    `ClickTargets.Learned` and `Shop.TradeHeights` were already `ILearnedClickStore` (stage 13), so nothing more there.
    Departures, and why: the interface is synchronous (`Interact`, not `InteractAsync`), like every step round it until
    the steps turn asynchronous; and with the hook in, the corpse's last try (`Click(..., onScreen: true)`, Bot.Survival)
    still searches the screen, through a `ScreenSearchTargeter` `ClickTargets` makes for that alone (never registered
    in the provider): it was added because the hooked click left a corpse lying five times over, and removing it
    without finding why that click failed would be a behaviour change without its root cause, so it waits for its own
    `behaviour:` commit with the evidence. `UnitTargetingTests` pin that `ScreenSearchTargeter` cannot be resolved (nor
    is registered) with a hook, that only it is without one, the provider's choice of each (with the installed game),
    the memory click's record, aim and button, the screen search's learning, its give-up and its points against the
    old `Candidates`. Built and unit-tested only, as this run asked; no live run yet.
    Deferred live check: a `--trail` run with the hook in: a warp taken, a door opened (Andariel's), an NPC talked to,
    a chest opened, an item picked up, a town portal taken, each through the memory click (no "Learned where to click"
    or "Searching the screen" line unless the corpse's last try came); casts on a monster still hold the hover
    (`Bot.Hover` now the targeter's override); a corpse picked up; no new Idle or Slow line against the baseline (the
    waits named `ClickTargets.Interact` as before).

19. **No hook leak.** Remove `IGameInput.Hook`. Code that needs the hover takes `IUnitTargeter`; code that needs the
    aim or Shift takes `IInputHook`.
    *Working:* a pure refactor, kept apart from the move of stage 17. *Verify:* the live click list of stage 17.
    *Done.* `IGameInput.Hook` is gone (from the interface, `InstrumentedGameInput`, `WindowMessageInput` and the
    SampleBot's `RecordedGameInput`). `IInputHook` is section 5.2's shape: `Aim`, `Shift` and `Blocked` (a property,
    the new `BlockedCalls` record struct in `Steps`, compared by value as `Quests`' log line needs). The writes into the
    game go through `IProcessMemoryWriter` (`D2Dotnet.Memory`, the facts project, as section 3 places it), implemented
    by `ProcessMemoryWriter` in `D2Dotnet.Automation.Windows`, which the hook makes over its own process handle
    (`InputHook.Memory`: the same `WriteProcessMemory` and the same exception `InputHook.WriteGame` had, which is gone).
    `HoveredUnitOverride` and `MemoryUnitTargeter` take the writer instead of the hook; `WindowMessageInput` takes
    `IInputHook` (it needs only the aim and Shift); `AddUnitTargeting(services, hook, memory, playerPosition)` registers
    the writer beside the hook and refuses a hook without one. In the SampleBot, `Bot` is given the installed hook
    (`InputHook?`, after the targeter; `Program.cs` passes it to the provider's bot and to the title and selection
    bots) and offers `Hook` (`IInputHook?`, for the blocked calls) and `Memory` (`IProcessMemoryWriter?`, for
    `SkillBinder`'s writes, still none without the hook); its own targeter is made from it as before; `ClickTargets.Click`
    clicks through memory when the targeter is the `MemoryUnitTargeter` (which it is exactly when the hook is in).
    Departures, and why: `Release`, `AimOn` and `Calls()` leave the interface but stay public on `InputHook`: `Release`
    has no caller outside the hook, and `AimOn`/`Calls()` are diagnostics (the hang probe's step stall line, `D2_HOOK`)
    that belong to the Windows type, which the SampleBot keeps privately in `Bot`. The aim keeps its `(int X, int Y)`
    tuple rather than section 5.2's `ScreenPoint`, which does not exist yet (it comes with the steps' own types, as for
    `IGameInput`). `NoHookLeakTests` pin that no input has a `Hook`, `IInputHook`'s three members, that the hook writes
    only through its writer (no `WriteGame`; `ProcessMemoryWriter` made by the hook alone), that no source reaches a
    hook through an input, that `AddUnitTargeting` refuses a hook without its writer, the override's write of the held
    unit through the writer, and `BlockedCalls`' value equality; `InputStackTests`, `UnitTargetingTests` and
    `HeartbeatTests` follow. Built and unit-tested only, as this run asked; no live run yet.
    Deferred live check: a `--trail` run with the user on the mouse (the pointer never moves, the game never takes the
    focus): stage 17's click list (a warp, an NPC, a chest, a waypoint destination, a shop buy and sell, the stash tabs,
    the cube, a skill bind: "Bound <skill> to slot N", now written through `InputHook.Memory`); casts on a monster hold
    the hover; Andariel's door opened through the memory click; the "Input hook: the game asked N times to move the
    cursor..." line when the counts change; a stall's hang-probe line still with the game's reads and "aim told"; no new
    Idle or Slow line against the baseline.

20. **Casting and binding.** `SkillCaster` from the select-and-cast of `TeleportTo` and `CastTownPortal`
    (1878-1942, 3480-3529) and `Combat.Select/KeyFor` (186-203); `SkillBinder` becomes `SkillHotkeys` over
    `IProcessMemoryWriter`; one bind list (the `SkillsToBind` union) replaces Bot.cs:70, Quests.cs:916 and
    Program.cs:1746; `Press/KeyOf` become `VirtualKey` extensions.
    *Working:* for the Sorceress the union equals today's list (test). *Verify:* live: a rebind after a new game, a
    town portal, a teleport hop.
    *Done.* `D2Dotnet.Automation.Steps` holds `ISkillCaster`/`SkillCaster`, `ISkillHotkeys`/`SkillHotkeys` and
    `VirtualKeys`. `SkillCaster.KeyFor` is `ClassCombat.KeyFor`; `SelectRight(player, skill, timing, why)` is the select
    of `ClassCombat.Select` (`SkillSelectTiming.InFight`: 150 ms from before the press, the key again at each 15 ms poll
    of the last 75 ms) and of `TeleportTo` (`SkillSelectTiming.Travel`: 500 ms from the press, the key again at 330 to
    300 ms left), returning `Selected`, `NoKey` or `NotSelected`, so the callers keep their log lines and the rebind
    (`Bot.SkillKeyFailed`) in the same order; `PressOrCast` is `CastTownPortal`'s key-or-click step (20 and 40 ms).
    `SkillHotkeys.EnsureBound` is `SkillBinder.Bind` verbatim, writing through `IProcessMemoryWriter` (nothing bound
    without the hook), given the bot's reader, player, clock, `ClosePanels`, `RefreshKeys` and `Failure`; its "Bound
    <skill> to slot N." line through `[LoggerMessage]`. `SkillHotkeys.BindList(cast, mobility)` is the union (the cast
    skills, the mobility skills, the Tome of Town Portal, each once); `ClassCombat.SkillsToBind(class)` gives it the
    attack skills and Teleport and replaces the three lists (`Bot.BindSkillKeys`, the quests' town visit, `D2_BIND`).
    `KeyBinding.VirtualKey()` and `IGameInput.Press(binding)` are `Bot.KeyOf` and `Bot.Press`. `Bot` offers `Hotkeys` and
    `Caster` (made on first use); `SkillBinder.Bind`, `Bot.KeyOf`, `Bot.Press` and `ClassCombat.KeyFor` stay as
    forwarders. Departures, and why: the steps stay synchronous (`SelectRight`, not section 5.2's `SelectRightAsync`, as
    for `IUnitTargeter`); the casts' aim stays with the callers (`TeleportTo`'s aim, hover read and click are travel
    telemetry, and the screen projection is the Windows `GameWindow`'s), so `CastAtAsync`/`CastAtUnitAsync` wait for the
    actions; `CanCast`/`ManaCostOf` stay on `Bot` (they read the fight's mana reserve rules, which move with combat);
    `SetLeftSkillAsync` stays in the SampleBot as `SkillBinder.MakeLeftAttack` (it clicks icons found in pictures of the
    window, which the OS-neutral project cannot take); the profile and the mobilities do not exist yet, so the union's
    inputs are `ClassCombat.AttackSkillsOf` and Teleport. In a fight's select the time is read before the player, so the
    player is read once a poll before the last 75 ms rather than twice (only the heartbeat's cadence differs). One
    behaviour commit: `D2_BIND` binds the one list, so Teleport too (its list alone lacked it). `SkillCastingTests` pin
    that for the Sorceress the union equals the list bound before (and D2_BIND's differs by Teleport alone), each class's
    list, the keys of a binding, an unbound press stopping the bot, and the presses of both timings on a fake clock (6 in
    a fight, 3 travelling). Built and unit-tested only, as this run asked; no live run yet.
    Deferred live check: a `--trail` run: after a new game (the saved hotkeys loaded), "Bound <skill> to slot N." lines
    for Teleport, the attack skills and the tome, and no "key did not select it" loop after; a town portal cast from the
    tome's key ("Town portal open N ms after the first key"); teleport hops along a level with no "No Teleport: its key
    did not make it the right skill" line and the hop telemetry as the baseline; in a fight the skill switches
    (Meteor, Fire Ball) as before; `D2_BIND=1` binds Teleport too; no new Idle or Slow line against the baseline.

21. **Panels I.** `GameUi` (HD layout clicks, stat and skill spending), `InventoryPanel`, `StashPanel`'s geometry,
    tabs and stacked slots, and `GoldDialog` into `Steps.Panels`, laid out from `HdLayout`/`StashLayout` singletons.
    *Working:* TownChores calls the panels through forwarders. *Verify:* live: stash, take, stacked tabs, gold in
    and out, spending a stat point.
    *Done.* `D2Dotnet.Automation.Steps.Panels` holds `GameUi` (GameUi.cs verbatim: the stat and skill points, the
    left and right panels' clicks, `ClosePanels`; its reader, data, input, window, player, keys, clock, calibration store
    and failure given to it, its three log lines through `[LoggerMessage]`, the deadlines on the clock's time),
    `InventoryPanel` (its grid, `Open`, `Close`, `FreePlace`), `StashPanel` (the tab constants, `ShowTab`,
    `ShowPersonalTabOnceOpen`, the personal tab's grid and `FreePlace`, `SlotCentre`, `StackTab`), `GoldDialog`
    (`OpenDeposit`, `OpenWithdraw`, `TypeAmount`, `Confirm`: the steps of `TownChores.StashGold`, `WithdrawGold` and
    `WithdrawForPotions`, each wait keeping its caller's name), `HdLayout` (one immutable `Default`: every number the
    SampleBot held, with `PanelGrid` and `PanelTabs`) and `StashLayout` (`StashPanel.LoadSlots` as `Parse`/`From(files)`).
    `IClientArea` (Steps) is the window's client area, implemented by `GameWindow`; `VirtualKeys` gains `Escape`, `Back`
    and `Return`. Program.cs reads the `StashLayout` once from the install and registers it and `HdLayout.Default` as
    singletons; `Bot` takes the stash layout (an optional last constructor parameter, given to all three bots of
    Program.cs, empty for the golden tests' bot) and offers `Ui`, `NewUi()` (each former `new GameUi(bot)`),
    `InventoryUi`, `StashUi` and `GoldUi`. The SampleBot's static `InventoryPanel` and `StashPanel` stay with one-line
    forwarders (geometry, `Open`/`Close`, `ShowTab`, `StackTab`, `FreePlace`; `SlotCentre` now takes the bot, whose
    layout it is), so TownChores and the quests call the panels through them; the old `GameUi` class is gone (the
    library's has the same members). Departures, and why: the stash's static `Slots` (a mutable static) is now the
    bot's `StashUi.Stash`; what goes in and out of the stash (`StoreTreasures`, `TakeUpgrades`, `Take`, the swap),
    opening it (it uses the stash object, `Bot.UseObject`), `Drink` and `RefillBelt` stay in the SampleBot until the
    stash service, the object interactor and the potion drinker move; the panels stay synchronous, as the other steps.
    `PanelsTests` pin the layout's numbers against the old constants, the forwarders' geometry, the clicks' points
    with and without a kept calibration, the gold dialog's keys, text and named waits, the stash tabs' clicks and waits,
    the stash slots parsed from a layout file, and that the SampleBot keeps no `GameUi`. Built and unit-tested only, as
    this run asked; no live run yet.
    Deferred live check: a `--trail` run with a town visit: treasures stashed ("Stashed the ... : of no use now, never
    sold.") and taken ("Took the ... from the stash"), runes and gems put on the gems and runes tabs ("Put N runes and
    gems on the stash's gems and runes tabs") and one taken from a stacked slot ("from the stash's stacks"); gold in
    ("Stashed N gold") and out ("Took N gold out of the stash"), the dialog's amount typed over; a stat point and a
    skill point spent after a level-up ("Spent a stat point on ...", "Spent a skill point on ...") with the kept
    calibration; the belt refilled from the inventory; the screenshots showing the clicks on the right tabs and cells;
    no new Idle or Slow line against the baseline.

22. **Panels II.** `VendorPanel` (OpenTrade, BuyThis, Buy, AllGoods, tabs), `WaypointPanel` (the library's
    `Areas.Waypoints` tab and row table instead of Bot.cs:491/680), `NpcDialog` (`Shop.ChooseOption`,
    `ChooseOptionByKeys`), `ImbuePanel` (QuestsAct2.cs:199-231) and `CubePanel` (QuestsAct3.cs:626-790).
    *Working:* forwarders. *Verify:* live: buying potions and keys, a waypoint in each act, the Horadric Staff
    placed, a cube transmute.
    *Done.* `D2Dotnet.Automation.Steps.Panels` holds `NpcDialog` (`Shop.ChooseOption` and `ChooseOptionByKeys`
    verbatim: Home, Down, Enter, then the clicks up the NPC with the learned heights of `ILearnedClickStore`; opening
    and closing the dialog and the aim through the first migration seam, `D2Dotnet.Automation.Migration.ILegacyNpcDialog`,
    which `Bot` implements, until `NpcInteractor` moves at stage 33), `VendorPanel` (`Purse`, `IsOpen`, `OpenTrade`,
    `TradeOption`, `IsHireling`, `ShowTab`, `BuyThis`, `Buy`, `AllGoods`, `OpenPotionShop`), `WaypointPanel` (`HasWaypoint`
    and `PlaceOf` from `Areas.Waypoints`, `Choose`: the 400 ms, the act's tab, 300 ms, the row; `CloseIfOpen`: the Esc),
    `ImbuePanel` (`IsOpen` on the `ImbueItemsPanel` widget, `PickUp`, `Drop`, `Accept`) and `CubePanel` (`Open` with its 2 s
    poll, `OpenAndSettle`, `PickUpFromInventory`, `ClickCells`, `Transmute`, `PutInInventory`, `EmptyGrid`), all laid out
    from `HdLayout` (new: `VendorTabs`, `VendorGrid`, `WaypointTabs`, `WaypointRow`, `WaypointRowStep`, `WaypointRowInset`,
    `ImbueDrop`, `ImbueAccept`, `CubeGrid`, `CubeTransmute`; the numbers unchanged). `VirtualKeys` gains `Home` and `Down`.
    `Bot` offers `DialogUi`, `VendorUi`, `VendorOn(ui)` (the shop over the town chores' own `GameUi`, as the clicks went
    before), `WaypointUi`, `ImbueUi` and `CubeUi`. `Shop`'s members stay as one-line forwarders; `UseWaypoint`,
    `ActivateWaypoint` and `ActivateWaypointHereOnce` ask `WaypointPanel.HasWaypoint` instead of levels.txt's `Waypoint <
    255`, and `UseWaypoint` clicks through `WaypointUi.Choose` (the tab and row from the table, from 1, instead of
    levels.txt's column counted from the act's first: the same places, which `D2GoGameOracleTests` pins against d2go);
    `PlaceStaff` and `HoradricCube` click through `ImbueUi` and `CubeUi`. Every wait keeps its old name. Departures, and
    why: the shop needs two things that are the town chores' (whether the mercenary is dead, from
    `TownChores.MercenaryDead`; the gold kept for repairs, `Shop.RepairReserve`, none for scrolls), so `OpenTrade` takes
    a `Func<bool>` (read only for a hireling, as before) and `Buy` a `keepGold` (`Purse() < keepGold` is the old
    `Purse < RepairReserve && !IsScroll`, as the purse is never below 0); the orchestration of the orifice and the cube
    (walking there, the screenshots, what goes in, the room made for what comes out, a stray item dropped and ignored, the
    `Stuck` checks) stays in the quests until the cube service and the object interactor move, since it calls L3 members
    of the bot; `WaypointsOf` still lists levels.txt's waypoints in id order (its order is the bot's choice of which to
    activate, a behaviour this stage does not touch); the deadlines read the clock's time. `PanelsTests` (now partial,
    `PanelsIITests.cs`) pin the new layout numbers against the old constants, the waypoint table's places for each act
    (from 0, no gap in any tab), the waypoint panel's, the orifice's and the cube's clicks and named waits at the
    reference size, the Trade row against `Shop.TradeOption`, and that the SampleBot keeps none of the old constants and
    implements the seam. Built and unit-tested only, as this run asked; no live run yet.
    Deferred live check: a `--trail` run with a town visit in each act: potions, scrolls and keys bought ("Bought N
    ScrollOfTownPortal.", "Bought N Key."), the shop opened by the keys ("Could not pick option ..." absent, or followed by
    the clicks that open it), Asheara's shop with the mercenary alive and dead, Jamella's potion shop opened past Gamble,
    a base or gear bought ("Bought Superior ... for N gold."); a waypoint taken in each act (the right act's tab and row
    clicked, "The waypoint did not take the player to ..." absent) and one activated; the Horadric Staff placed in the
    orifice ("The Horadric Staff is in the orifice.", with the screenshots of the drop and the button); a cube transmute
    (Khalim's Will, a rune upgrade or a rejuvenation: "The cube made a ..."); Warriv's Go East and Meshif's Sail East
    through the keys; no new Idle or Slow line against the baseline (the waits named "Shop.*", "UseWaypoint",
    "SevenTombsQuest.PlaceStaff", "HoradricCube.*" as before).

**Phase E: actions**

23. **Heartbeat at clock waits.** Turn on `ClockOptions.BeatOnWait`: every clock wait becomes a safe point, so the
    End key, a death, an arrival and a stall are noticed during long waits too.
    *Working:* a `behaviour:` commit. *Verify:* live: End during a town visit stops at once; a death during a
    cinematic wait is handled; the watchdog shows no heartbeat gap over 500 ms in an Act 1 run.
    *Done.* `D2Dotnet.Automation.World` holds `ClockOptions` (`BeatOnWait`, off by default; `BeatEvery`, 100 ms) and
    `IGameClock.BeatOn(heartbeat)`, which makes the waits on the calling thread safe points of that heartbeat until its
    scope is disposed (an outer one is then given back). With `BeatOnWait` a `Sleep`, `DelayAsync` or `UntilAsync` beats
    it after waiting, and a wait longer than `BeatEvery` is cut into slices of `BeatEvery` with a beat between (the
    slices end when the whole wait has passed, so the beats' time is inside the wait, not added to it; each slice is
    shown on the thread for the idle log and moves the generation on, so the beat reads afresh). A beat is never made
    more often than `BeatEvery` (the heartbeat's own `LastBeat` counts: the reads of `Bot.Player()` between short waits
    add none, which keeps the cost to at most ten reads a second), never inside a beat (`Heartbeat.BeatingOnThisThread`
    and the clock's own mark: a guard's screenshot waits) and never on another thread (the hover writer, the probes,
    the idle log). The guard's exception ends the wait there. `WaitHeartbeat` is what a wait beats: the bot's own
    `Heartbeat` (the same guards and `LastBeat`) on one read of the player, except in the two cases a wait meets and a
    read of the player does not: out of a game (the menus, a load between games: a read of the player would stop the
    bot with "Not in a game any more.", but a wait there is the bot's own business) and while a death is being handled
    (`DeathGuard.Reported`, set by its throw and cleared by a beat that sees her alive: the death screen's screenshot
    and Esc waits would otherwise throw the death again inside its handler); in both only the stop key is checked.
    `HeartbeatGapMonitor` is section 7.1's watchdog: it only reads, notes when `LastBeat` falls over 500 ms behind
    while she is in play, and gives `No heartbeat for 1.2 s in Step "..."` when the next beat comes (the step when the
    beat went missing; out of play, a load or dead, there is no gap, and the time out of play does not start one).
    `AddD2Automation` registers `ClockOptions` with `TryAdd` and gives them to its clock. In the SampleBot, `BotClock`'s
    clock has `BeatOnWait` on (the `behaviour:` commit), the composition root registers its options, `BotHeartbeat`
    offers `Stop` and `AtWaits`, Program.cs makes the bot's thread (the one that runs the quests, after the bot is
    resolved) a safe point of `AtWaits` and starts `Bot.StartHeartbeatGapLog` (a thread reading ten times a second; in
    play is in a game, alive, no load). The bots of the title screen and the character selection are not given one:
    their waits are as before. Departures, and why: the safe point belongs to a thread, not to an async flow (an
    `AsyncLocal` would flow into every thread the bot starts, the probes included, and beat there); `DelayAsync` and
    `UntilAsync` take the calling thread's as they begin and keep it to their end, which is all the synchronous
    SampleBot needs; stage 60 makes it the flow's before the first wait goes async (noted there). `IHeartbeat` gained no
    member: the beat at a wait is `Beat()`, and `Heartbeat.NewContext(player)` with `HeartbeatContext(state, now,
    player)` lets `WaitHeartbeat` run the guards on the read it made (a second read could find the game gone between
    the two). `HeartbeatAtWaitsTests` pin the beat off by default, the beat after a wait and its rate, the beats within
    a long wait and its length, a guard's exception ending a long and an infinite wait, no beat on another thread, the
    scope given back, no beat inside a beat (also inside `Bot.Player()`'s), the async waits, the End key through the
    bot's own pieces, `WaitHeartbeat` out of a game and during a death (a read of the player still throws it, the next
    death is one again), the gap monitor's line and its out-of-play rule, `AddD2Automation`'s options and the SampleBot's
    clock. Built and unit-tested only, as this run asked; no live run yet.
    Deferred live check: a `--trail` Act 1 run with a town visit: End held during the town visit (a shop or stash
    dialog, a long `Shop.*` or `StashPanel.*` wait) stops her within a fraction of a second with "End pressed." and exit
    code 1; End held during a load between games stops her too; a death during a long wait (a cinematic, a quest giver's
    speech, a portal's load; or provoke one by standing her in a fight) gives one "Died in ..." and one "died"
    screenshot, Esc on the death screen with no second death thrown from its waits, then the corpse run as before; no
    spurious death or stop while she saves and exits or makes a new game (the waits there are out of a game); the
    "arrived in <area>" screenshots still show the new area, not a black loading screen taken earlier than before; the
    log's `No heartbeat for N s in Step "..."` lines are few and each names a real blocking step (a path search, a map
    generation), none over 500 ms in an Act 1 run, or each one fixed at its root; the Idle and Slow lines unchanged
    against the baseline (the beats add no stretch; no "Slow: the wait in ... took" from a beat's screenshot).

24. **Survival in shadow.** Cut `DrinkIfNeeded`'s decision tree (3870-3990) into `DefaultSurvivalPolicy` +
    `SurvivalOptions`, verbatim. The old code still acts; the new policy is evaluated beside it and every
    disagreement is logged as `Shadow survival: old=..., new=...`.
    *Working:* the old code acts. *Verify:* a full Act 1-2 run with no disagreement, a forced low-life (leave the
    game) and a mana-out wait among the cases.
    *Done.* `D2Dotnet.Automation.Survival` holds `ISurvivalPolicy`, `DefaultSurvivalPolicy`, `SurvivalOptions` (with
    `LifeByDifficulty`), `SurvivalContext` (+ `LifeReading`, `SurvivalTimers`) and `SurvivalDecision` (+
    `SurvivalAction`: Continue, DrinkRejuvenation, DrinkHealing, DrinkMana, DrinkAntidote, DrinkThawing, WaitForMana,
    Retreat, LeaveGame). The policy is DrinkIfNeeded's tree (Bot.Survival.cs) moved verbatim with its comments, each
    read a context field, each drink or throw a decision; a drink the old code tried and that could fail (a
    rejuvenation, an antidote, a thawing potion, one from the inventory) is decided by whether the context shows one to
    drink; the gold farming branch (`FleeWithoutPotions`) is in it too. A decision carries what stage 25's actor needs
    to keep the old state: `Need` (the potion asked for, which stamps the healing or mana time even with none to
    drink), `BeltPotion` (the item, so its column; null: the inventory), `Emergency` (a rejuvenation as a way out:
    stamps its time, clears the life seen) and `FleeToTown`. `SurvivalOptions` holds LeaveBelow 25/40/50, the 10 beside
    her own portal in a boss's lair, 70 with an act boss and 60 with a super unique in a hit-and-run level, the fall of
    20 within 2 s, the +20 curse margin, healing below 70 and mana below 30; the other numbers (1 s between potions,
    3 s between rejuvenations, the ranges 10/12/15/20/25/30...) stay literals in the tree, as they were.
    `AddD2Automation` registers `SurvivalOptions` and `ISurvivalPolicy` (a singleton: the policy holds no state; the
    game scope of section 8 takes it when stage 40 makes profiles). In the SampleBot, `Bot` takes the policy (the
    composition root's), `Bot.SurvivalShadow.cs` builds the context from the same reads (`SurvivalContextOf`: the
    enemies within 30, her own portal only in a hit-and-run level, the life seen with this reading added as the tree
    adds it) and evaluates it before the old tree runs (`DrinkByTheOldTree`, the old body, unchanged but for a note of
    what it decided at each exit: `OldSurvival(...)`, and `throw Shadowed(new LowLife(...))`, which notes the throw and
    returns the exception, so no catch was added); afterwards the two are compared on what they do, why, the potion
    asked for, whether it is a way out and, for a plain potion, the belt column or the inventory; a disagreement is
    logged as `Shadow survival: old=..., new=... (life, mana, monsters within 15, area)`, the same line at most once
    every 5 s (all are counted). A policy that throws is logged and leaves the old tree alone. Departures, and why: the
    poisoning bosses come from a delegate (`Func<MonsterId, bool>`, the game data's by the second constructor) and the
    belt layout's surplus from a context delegate (`HealingSurplus`, the SampleBot's `Shop.Surplus`), because the belt
    layout and the monster table have not moved; `SurvivalOptions.Melee` (section 6) is left to the stage that brings
    the first melee profile (44), since no numbers for it exist yet; the old `ActBosses`/`DangerousCurses` tables stay
    in the SampleBot beside the policy's own until stage 25 removes the old tree; the options are `init` records like
    `ClockOptions`, so section 4.4's `Configure` example would set them with `with`. `DefaultSurvivalPolicyTests` pin
    each branch (15 tests); `SurvivalShadowGoldenTests` runs the old tree with the policy beside it over every
    recorded moment with her life at 100, 55, 33 and 18% and her mana at 100 and 3% (4488 checks with eight life and three mana levels agreed too; cut for time: each run takes about 0.17 s, the potions' waits real), steady, falling fast and poisoned and
    cursed (a wait for mana is not run: 25 s of standing; an inventory drink is run with the inventory shown open),
    asserts no disagreement and pins the policy's decisions in `Golden/Survival.txt` (1,496 checks in about 4 minutes: every one agreed; the recorded moments hold no Sorceress dry of mana, so no wait for mana came up). Built and unit-tested only, as this
    run asked; no live run yet.
    Deferred live check: a `--trail` Act 1-2 run (Den of Evil to the Summoner, a town visit, an act boss) with the
    shadow on: no `Shadow survival:` line in the log, or each one explained and fixed at its root (a read between the
    context and the old tree's own reads is the only expected source: a monster stepping into range in that instant);
    a forced low life (stand her in a pack until she leaves the game: one "Life is at N% with M monsters about" and the
    exit as before, no disagreement); a mana-out wait (a Sorceress emptied of mana potions with no monster near: "Mana
    is at N% and no mana potion is left: waiting for it to come back.", no disagreement); potions drunk as before
    (screenshots of a healing and a rejuvenation drunk mid-fight); the Idle and Slow lines unchanged against the
    baseline (the shadow adds one read of the inventory and the monsters a check, under a millisecond).

25. **Survival switch.** `SurvivalCheck` (the ~12 call sites unchanged) acts on the policy's decision through
    `PotionDrinker` (3992-4174 and `InventoryPanel.Drink` merged: one potion path), `TopUpMana` and `DrinkSpecial`.
    *Working:* the golden decisions are equal. *Verify:* live: potions mid-fight, a rejuvenation, an antidote, a
    retreat at 70% with an act boss; a screenshot of each.
    *Done.* The old tree (`DrinkByTheOldTree`) and the shadow (`Bot.SurvivalShadow.cs`) are gone. `DrinkIfNeeded` keeps
    its repair and mercenary parts and calls `SurvivalCheck.Check` (the ~12 call sites unchanged). In
    `D2Dotnet.Automation.Survival`: `SurvivalCheck` evaluates the policy and does what the tree did around its decisions,
    verbatim, with the same log lines: the life seen (`VitalsHistory`, the old `_lifeSeen`, also read by the Diablo
    fight; nothing added while gold farming dry, as before), the big blow's line and proof, the states line (when the
    tree would have reached it: past the ways out and the one-potion-a-second gate), each drink, the wait for mana, and
    `LowLifeException`/`NeedTownException` thrown with the decision's reason; the potion asked for marks its time
    (`Need`), a way out's rejuvenation clears the life seen, a flight from a fast fall marks its minute. `PotionDrinker` is
    the one potion path: `DrinkFromBelt` (the column's key), `DrinkFromInventory` (`InventoryPanel.Drink` merged; that
    stays as a forwarder), `Drink` (belt else inventory: `DrinkRejuvenation` and `DrinkSpecial` merged), and the times of
    the last potions (`_lastPotion`, `_lastHealing`, `_lifeAtHealing`, `_lastMana`, `_lastRejuvenation`, `_lastAntidote`,
    `_lastThawing`, `_lastFleeToTown`, out of `Bot`). `TopUpMana` stays on `Bot` (it fights and calls `DrinkIfNeeded`,
    not moved) and drinks through the drinker. What the check still reads through the bot (the context's read, the
    player, the enemies, a big blow's surroundings and proof) is the seam `Migration.ILegacySurvival`, implemented in
    `Bot.SurvivalCheck.cs`. `LowLife` and `NeedTown` are now aliases of the library's `LowLifeException` and
    `NeedTownException` (section 7.2, derived from `AutomationInterruptedException`; every catch of the SampleBot
    filters `BotStopped` or names them, so none catches differently). `Bot.DangerousCurses` forwards to the policy's
    table; `FleeWithoutPotions` went (the policy holds it). Departures, and why: a drink the policy chose that cannot be
    drunk after all (the potion gone between the read and the drink, which the old tree answered by going on down its
    branches) is decided again on a new read, up to three times, and a potion's time is marked only once it is acted on,
    so the second decision sees the times the old tree's later branches saw; the log lines go through `[LoggerMessage]`
    in the same words. `SurvivalSwitchGoldenTests` (the shadow test turned round) run the check over every recorded
    moment at the same lives, manas and modes: the policy's decisions are the 1,496 pinned at stage 24 (unchanged
    `Golden/Survival.txt`), and at every one the check acted on exactly that decision: the belt key of the potion's
    column, or a right click in the inventory, or the interrupt with the decision's reason (1,496 of 1,496, about 3.5
    min); `VitalsHistoryTests` pin the history. Built and unit-tested only, as this run asked; no live run yet.
    Deferred live check: a `--trail` run through fights (Act 1-2, then an act boss): potions drunk mid-fight from the
    belt ("Life N%, mana M%: drinking from belt column C.") and from the inventory with a full belt; a rejuvenation as a
    way out ("a rejuvenation potion (...)"); an antidote at Andariel or a poisoned spider ("poisoned: drinking an
    antidote."); the retreat at 70% with an act boss through her standing portal (NeedTown "with a boss near"); a forced
    low life leaving the game (LowLife, same message as before); a Sorceress's wait for mana; `TopUpMana` before
    Mephisto's moat; a screenshot of each, the potion seen used in the belt, and the Idle and Slow lines unchanged against
    the baseline (no new "DrinkIfNeeded" or "InventoryPanel.Drink" wait).

26. **Session and death.** `GameSessionManager` (GameSession.cs) with **one** `NewGameAsync` path and
    `IGameLifecycleHandler`s (corpse pickup before leaving and after entering, rebinding) replacing the six direct
    exits (Bot.cs:213, 229, 436; CorpseGuard.cs:85/93; CountessRunesQuest.cs:75; GoldFarmQuest.cs:114;
    Program.cs:1804). `GameEntry` from Program.cs (title screen, offline character, enter game). `DeathRecovery`,
    `CorpseRecovery` + `ICorpseStore`, `Retreat` + `RetreatOptions`, and `NewGameFallbackBudget` (still once per
    process).
    *Working:* each old site calls the one path; clearing `_portalArea` on every path is a separate `behaviour:`
    commit. *Verify:* live: a death and corpse recovery, an exit-and-retry, a cold start.
    *Done.* In `D2Dotnet.Automation.Session`: `GameSessionManager.NewGame` is the one new-game path (GameSession.NewGame
    moved verbatim: Save and Exit with its 45 s of tries and the death while leaving, Play, the waits, the same log lines),
    with `NewGameOn`, `StartFromCharacterSelection` and `LeaveForOnlineSelection`; `GameEntry` holds Play and the
    difficulty choice, the clicks and waits, the offline character's selection, the start from the character selection
    and Program.cs's title screen (`PassTitleScreen`); `IGameLifecycleHandler` (`Order`, `BeforeLeaving`,
    `AfterEntering`, with a `GameLifecycleContext` of `GameEntryKind` and difficulty) and `NewGameFallbackBudget` (once per
    process, as `_newGameForRoute` was). In `D2Dotnet.Automation.Survival`: `CorpseRecovery` (CorpseGuard over
    `ICorpseStore`), `CorpsePickupHandler` (NewGame's two corpse checks, order 200, only around a new game as before),
    `DeathRecovery` (`ComeBack`, `Respawn`, and CorpseGuard.Recover as `RecoverAtStart`), `Retreat` + `RetreatOptions`
    (the hit-and-run levels, the 3 and 10 minute window; `_retreating`, `_lastRetreat`, `_avoided`, `QuickReturn` are its
    state). Seams `ILegacySession`, `ILegacyDeath` and `ILegacyRetreat` are implemented in `Bot.Session.cs`; the SampleBot's
    `SkillKeysOnEntry` handler (order 100) binds the skill keys again after every entry, as both old paths did. Every old
    site calls the one path (the route's fallback, ExitAndRetry, Respawn, the corpse at the start, the Countess's runs,
    gold farming, `--new-game`, the quests' and levelling's new games, the next difficulty); GameSession.cs and
    CorpseGuard.cs are gone, their callers changed; Bot's `ComeBackFromDeath`, `Respawn`, `Retreat`, `IsAvoided` and
    `QuickReturn` forward. `AddD2Automation` registers `RetreatOptions` and the budget. The `behaviour:` commit adds
    `ForgetPortalOnNewGame` (order 0: the portal's area forgotten before leaving and after entering, on every path;
    ExitAndRetry's own clearing goes; stage 27's `PortalTracker` takes it over). Departures, and why: the path is
    synchronous (`NewGame`, not `NewGameAsync`): the async conversion of Session is stage 63's; `IDeathPolicy` and
    `IRetreatPolicy` (section 5.4) are not made, since each has one policy today (principle 6: options first, an interface
    with the second); the handlers are told how she came in (`GameEntryKind`), because the corpse checks ran only around
    a new game and the key binding after both, and doing the corpse after a start from the character selection would
    change behaviour; the log lines go through one `[LoggerMessage]` per class carrying the old words unchanged; the times
    come from the clock's `TimeProvider` (the system's in the bot, so the same). Tests: `RetreatTests`,
    `CorpseAndDeathTests`, `NewGameFallbackBudgetTests` (21, green). Built and unit-tested only, as this run asked; no
    live run yet.
    Deferred live check: a `--trail` run with a death (forced low in a level, or a boss): "Died in X. Pressing Esc...",
    "A corpse to pick up (died in X)", "A new game, for the corpse to come to town.", "In a new game: seed ...", the
    skill keys bound, the corpse picked up ("The corpse is picked up: all her gear is back (N items).") and a screenshot of
    each; a LowLife exit-and-retry ("... Leaving the game to try again.") and the town visit after it with no portal back
    to the old game's area looked for; a retreat by portal and a second one within 3 minutes avoiding the area ("X:
    retreating from it twice in a row; avoiding it for ten minutes."); a cold start from the title screen and from the
    character selection ("Past the title screen", "At the character selection: starting a game on D."), and the corpse at
    the start (a run started dead or with corpse-pending.txt set); the Idle and Slow lines unchanged against the baseline
    (no new wait named GameSession.*, ComeBackFromDeath or CorpseGuard.*).

27. **Town portals.** `TownPortalService` (TownPortalHome, EnterTownPortal, OwnPortalHere, OpenPortalHere,
    ReturnThroughPortal, TakePortalBack), `PortalTracker`, `ArrivalOptions` (the ambush rule).
    *Working:* forwarders. *Verify:* live: a portal home and back from a fight, an ambush on the return.
    *Done.* In `D2Dotnet.Automation.Town`: `TownPortalService` holds Bot.Portals.cs's TownPortalHome, EnterTownPortal,
    OwnPortalHere, OpenPortalHere, ReturnThroughPortal, TakePortalBack, ClearOfPortalArrival and CastTownPortal, moved
    verbatim with their comments and log lines (through one `[LoggerMessage]`); `PortalTracker` is the area of the portal
    left standing (was `_portalArea`) and is itself the lifecycle handler of order 0 that forgets it before leaving and
    after entering, so stage 26's `ForgetPortalOnNewGame` went; `ArrivalOptions` holds the ambush rule (5 within 10, or a
    super unique or an act boss, `AmbushBosses` = the old `Bot.ActBosses`; the portal read again 4 x 250 ms within 12) and
    ClearOfPortalArrival's numbers (a boss within 15 or 4 within 8; 18 from a boss, 8 from the rest; a hop of 24, a path of
    40, 12 steps on foot), with the two rules as `IsAmbush` and `NeedsClearing`. (The ambush rule is gone since
    2026-12-14: her own portal closes as she comes back by it, so there was never one to go back through; `AmbushBosses`
    count as bosses beside the portal.) The hit-and-run levels and the avoided
    areas are the `Retreat`'s (stage 26). What the service still borrows from the bot is the seam
    `Migration.ILegacyTownPortal` (the player and the town, the act map's route length, UseObject, the click through
    memory with its recording, the loading screen and the wait for an area, DrinkIfNeeded, ClearCursor, ClosePanels, the
    fights' reads, Teleport, the walk, CanCast, Aim, Failure and Proof), implemented in `Bot.Portals.cs`, whose members
    now forward (`ForgetPortal`, `TakePortalBack`, `TownPortalHome`, `OwnPortalHere`, `OpenPortalHere`,
    `ReturnThroughPortal`). `AddD2Automation` registers `ArrivalOptions`; Program passes them to the bot. Departures, and
    why: TakePortalBack's test of the portal's worth is the pure `TownPortalService.WorthTakingBack` (same order: the
    portal in town read last, only when the rest holds), so it can be pinned; the times come from the clock's
    `TimeProvider` (the system's in the bot, so the same); the step and the reason go through `IActivityReporter`, which
    `Bot.Step` and `Bot.Because` already forwarded to. Tests: `TownPortalTests` (29, green: the tracker and its handler,
    the options' defaults against the bot's tables, the ambush and clearing rules, the worth of the portal back, and the
    service's TakePortalBack, ReturnThroughPortal, OwnPortalHere and TownPortalHome over a faked game). Built and
    unit-tested only, as this run asked; no live run yet.
    Deferred live check: a `--trail` run with a portal home from a fight ("The town portal is up after N s.", "Town portal
    open N ms after the first key.", "Into the town portal: in after N s, N clicks, portal modes [...]") and back through it
    ("Back to X through the town portal." with no idle stretch), an act boss's standing portal ("A town portal opened in X,
    left standing as the way out.", then "To her town portal standing at ..." on the retreat and "Back to X through her
    town portal."), an arrival beside the boss stepped clear of ("Out of the portal beside X (N away): teleported clear to
    ..."), and an ambush on the return in a lair ("Back through the portal into N monsters waiting at it: ...", the proof
    "a pack at the portal"); after a new game no "Back to X through the town portal." for the old game's area; a screenshot
    of each, and the Idle and Slow lines unchanged against the baseline (no new wait named TownPortalHome,
    EnterTownPortal, CastTownPortal, OpenPortalHere or TakePortalBack).

28. **Mobility.** `TeleportPlanner` (NextTeleport, CanTeleportBy, TeleportHop/Reach/Across, `_badLandings`,
    `_noTeleportPath`; 4358-4453), `TeleportMobility` (TeleportTo, TimedTeleport, hop telemetry), `WalkMobility`
    (FollowPath 1785-1876, MoveTo 1944-1965) and `IMovement`. `CastTiming` keeps `CastMs = 550` for the Sorceress
    in this stage.
    *Working:* `Bot.TeleportTo/MoveTo/FollowPath` forward. *Verify:* the `NextTeleport` golden tests; live travel
    through Act 1, the Arcane Sanctuary and the Durance with hop telemetry equal to the baseline.
    *Done.* In `D2Dotnet.Automation.Movement`: `TeleportPlanner` holds Bot.Teleport.cs's CanTeleportBy and NextTeleport with
    the teleport path followed, the target with no way by teleport (`_noTeleportPath`) and the landings that did not move
    her (`_badLandings`), moved verbatim with their comments; its numbers are `TeleportOptions` (Hop 18, Reach 40, Across
    34, at a landing within 4, no path remembered 10 s, a last hop under 8 walked). `TeleportMobility` holds TeleportTo and
    TimedTeleport with the hop telemetry and the trip's summing-up line (`EndTrip`, was in Bot.WalkToCore's `finally`);
    `CastTiming.Cast` is the old `CastMs` (550 ms). `WalkMobility` holds FollowPath and MoveTo, the path walked last for the
    overlay (`Route`, `RouteAt`, `ShowRoute`), `TileSubtiles` and `StepLength`. `IMobility` (Kind, RequiredSkills,
    CanCrossHiddenWalls, CanUse, Score, MoveTo over a `MoveContext` of the player and whether she flees), `MobilityKind`,
    `IMovement` (Can, MoveTo, Escape) and its default `DefaultMovement` (the best usable mobility by score, the next tried
    when one does not move her; MoveTo is QuestsAct3's form, already within 3 or a teleport else a walk along the paths;
    Escape the fight's, a teleport with the fight's mana too else a straight run) are ready for stage 29. What the movement
    still borrows from the bot is the seam `Migration.ILegacyMovement` (the player, CanCast, SkillKeyFailed, Aim and the
    window's ToScreen, NoteFirstMove, DrinkIfNeeded, GridHere, Enemies, the hit noted while walking, StallFlags, the input
    watched at a step's start and told at a stall, ClosePanels, WalkTo), implemented in `Bot.Teleport.cs`, whose members
    now forward (`TeleportTo`, `TimedTeleport`, `NextTeleport`, `TeleportRoute`, `TeleportHop`, and Bot.Walk.cs's
    `FollowPath`, `MoveTo`, `Route`); `TeleportTravel` stays the bot's (it reads the retreat). `AddD2Automation` registers
    `TeleportOptions` and `CastTiming`; Program passes them to the bot. Departures, and why: the steps stay synchronous like
    every step round them (as `IUnitTargeter` did), so `IMovement` has `MoveTo`/`Escape` for section 5.3's
    `MoveToAsync`/`EscapeAsync`, and `IMobility` has a one-go `MoveTo` instead of `Plan`/`StepAsync` (the per-hop planning
    is the Walker's until stage 30); the class is `DefaultMovement`, not `Movement`, as a type named like its namespace is
    ambiguous; NextTeleport hands the walk the way ahead (was its write of `_walkPath`) through an out parameter, which the
    bot's forwarder writes; the hook's call counts and the window are the Windows project's, so the stall's input
    diagnostics go through the seam's `WatchInput`; the times come from the clock's `TimeProvider` (the system's in the
    bot, so the same), the `Timed` block's Slow line is logged by the planner in the same words, and the place in the walk
    goes through `IActivityReporter.Where`, which `Bot.Where` already forwarded to. Tests: `MovementTests` (the options
    against the bot's numbers, CanTeleportBy's reach and the bottom panel, NextTeleport's first landing, route, way ahead,
    path followed on, short last hop, 10 s without a path and a rejected landing; TeleportMobility in town, without the
    mana or a key, fleeing, the key bound again, the aim and the raw aim, the failed cast's 1.5/0.8 s, the animation waited
    out and the trip's line; WalkMobility's run, its 0.4 s stall, a path followed to its end, a fight ending a step, the
    stall's lines and Space, the hit noted; DefaultMovement's choices), green; `DecisionGoldenTests.Teleport_decisions`
    (Golden/Teleport.txt) now asks the planner and is unchanged. Built and unit-tested only, as this run asked; no live
    run yet.
    Deferred live check: a `--trail` run of travel through Act 1 (the Cold Plains to the Tamoe Highland), the Arcane
    Sanctuary and the Durance of Hate: "Teleport path to X: N hops (...)" and "Teleported N times on the way to X: a cast
    N s, between hops N s, N casts that did not move her (N s)." with the cast and between-hop times equal to the
    baseline's, no new "No Teleport: cast at ... but she did not move" or "The teleport to X did not move her" lines over
    the baseline, a walk in town and a walk stall ("Walk stalled at ...", then "Walk stalled: the game's reads since the
    step began: ...") logged as before, the overlay's walking and teleport routes still drawn; screenshots of a hop, a
    landing past a wall and the Durance; the Idle and Slow lines unchanged against the baseline (no new wait named
    TeleportTo, TimedTeleport, FollowPath or MoveTo, and "Slow: finding the teleport path" no more often).

29. **One teleport-else-walk.** Replace the 7+ copies in Bot.cs and the one at QuestsAct3.cs:236-243 with
    `IMovement.MoveToAsync`/`EscapeAsync`, one copy per commit.
    *Working:* each copy's fallback is the default. *Verify:* per commit, a live run that passes that copy (a dodge,
    a boss kite, the moat).
    *Done.* The copies took four shapes, so `IMovement` gained `Move(MoveRequest)` (returning the `MobilityKind` that moved
    her, or null) beside `MoveTo` and `Escape`: `MoveRequest` has `To` (the walk's spot), `CastTo` (a blink's or dash's
    spot, when farther), `Fleeing`, `Quick` and `Straight` (null: as fleeing says, which said both before; `MoveContext`
    gains them as `IsQuick`/`IsStraight`, which `TeleportMobility` and `WalkMobility` now read), `OnFootFirst`, `Cast`
    (false: on foot only) and `Trying` (told before each mobility is tried). `DefaultMovement.Move` asks each mobility's
    `CanUse` when it comes to it (the copies asked `CanCast` only after their walk failed). One copy per commit, eight in
    all: QuestsAct3's private `MoveTo` (the moat) is `IMovement.MoveTo`; `StepOutOfFire` and `DodgeLightning` are `Escape`;
    the fight's boss kite is `Move` with the far spot as `CastTo`, fleeing, not quick, its "teleported/walking" line said
    after a teleport and before a walk through `Trying`; the way to a clear shot and round a wall are `Move` with
    `OnFootFirst`, straight and quick (round a wall's landing along the path found before the walk, `Cast` false without
    one); the step back from a pack is `Move` with the hop 16 steps on as `CastTo`, `Cast` only past 4 steps, quick and
    straight; and `TownPortalService.ClearOfPortalArrival` (moved at stage 27) is `Move` with the safe spot as `CastTo`,
    quick and straight, the service taking the `IMovement` and `ILegacyTownPortal` losing `CanCast` and `MoveTo`.
    Departures, and why: synchronous `Move`/`Escape`, not `MoveToAsync`/`EscapeAsync` (stage 28's reason); without the
    mana for a cast the teleport is not tried, so `TeleportTo`'s "No Teleport: not the mana for it" line is no longer
    logged before such a walk (the moat, the boss kite); the step back's `canHop` is now the teleport's `CanUse` with her
    read at the move, not at the round's start (`canHop` stays for the kite limit). Left as they are, as they are not
    "teleport, else walk": the curse's and Diablo's beam's teleports (no walk after), the approach's teleport after two
    walks in a row that got her nowhere (it spans rounds of the fight), the stuck chain's teleport over a hidden wall
    (stage 31) and the walk's hops (`TeleportTravel`, stage 30). Tests: `MovementTests` gains six over `Move` (the kind
    returned, the boss kite's two spots and its walking line, the step back's `Cast`, `OnFootFirst`, `MoveContext`'s
    defaults, `TargetFor`), 40 green; `TownPortalTests` (green). Built and unit-tested only, as this run asked.
    Deferred live check: a `--trail` run that passes each copy: standing in fire ("Standing in fire at X: out to Y." then a
    teleport or a run out) and a lightning dodge ("Lightning at her (...): out of its way to X."); a boss kite (Andariel or
    Duriel: "<boss> at N: teleported to X, N from it (mana N)." and, with her mana low, "walking to" said before the walk);
    the step back from a pack ("Stepped back from ... teleported/walked in N ms") with the hop only past 4 steps; a clear
    shot and round a wall ("Could not walk to a clear shot at X: teleported to Y." only after a walk that did not move her);
    an arrival out of a portal beside a pack or boss ("Out of the portal beside ...: teleported clear to X."); and the moat
    (Act3TheGuardian: the bait, the stand and the lure as before, Mephisto killed); screenshots of a dodge, a boss kite and
    the moat; the Idle and Slow lines unchanged against the baseline.

30. **Walker and interjections.** `WalkToCore` (1201-1525) becomes `Walker` + `WalkSession` (per call) + the
    interjections (OncomingThreat, Loot, ShrineAndChest, BeltRefill) in the same order and at the same points; the
    re-entrancy flags go. Path caching and the danger cost stay inside `Walker`.
    *Working:* `Bot.WalkTo` forwards. *Verify:* live: a walk through the Black Marsh with chests, shrines and a pack
    on the way; Idle/Slow equal to the baseline.
    *Done.* In `D2Dotnet.Automation.Navigation`: `Walker` holds Bot.Walk.cs's WalkTo and WalkToCore, moved verbatim with
    their comments, with the path kept while she is still on it (1.5 s), the danger cost of a retreat (`Danger`), the way
    round monsters on the way (`MonstersOnWay`, both now public statics over positions for the tests) and Bot.Teleport.cs's
    NextTeleport (its write of `_walkPath` is the session's). `WalkSession` is the state of one call: `Target`, `What` and
    `Words` (was `_walkingToName` and `WalkingWords`), `Path` (was `_walkPath`, read by the fight's `MonsterToFight` through
    `Walker.Current`), `LastPath`/`LastPathAt` and `Failures`; `Walker.Current` is the innermost walk, put back to the outer
    one when a walk inside it ends (so a pick-up's walk no longer overwrites the outer path), and `WalkingTo` is its target.
    The hit noted on the way is the walker's (`HitWhileWalking`, was `_hitWhileWalking`; `ILegacyMovement.NoteHitWhileWalking`
    forwards to it). The chores at each step are `IInterjection`s run by an `InterjectionRunner` at the same point (fighting
    and not travelling by teleport) and in the same order: `OncomingThreatInterjection` (100: the monsters coming at her
    first, then the fight on the way), `LootInterjection` (200), `ShrineAndChestInterjection` (300, the shrines alone when
    travelling by teleport) and `BeltRefillInterjection` (400, not then), each with the step line and Slow line it had.
    `InterjectionContext.TravellingByTeleport` is asked once a step, when first wanted, so the shrines and the belt go by one
    answer as they did in one if/else. `NavigationStuckException` (World) is the walk's Stuck; the SampleBot's `Stuck` is a
    global alias of it, as `BotStopped` is. What the walk still borrows from the bot is the seam `Migration.ILegacyWalk`
    (Describe, ClearCursor, the rooms passed while exploring, TeleportTravel and the travel flag, the fight's reads and
    FightNearby, MonsterToFight, the class's Meteor, PickUpNearby, UseNearbyObjects, RefillBeltWhenQuiet, the stuck doors,
    OpenDoorInWay, the door being opened and a blocking door opened, the screenshot), implemented in `Bot.Walker.cs`, which
    builds the walker and its four interjections; `Bot.WalkTo` and `Bot.WalkingTo` forward. Departures, and why: `Run`, not
    `RunAsync` (stage 28's reason: the steps stay synchronous); OncomingThreat and the fight on the way that follows it are
    one interjection, as they shared one Slow line ("looking for a fight on the way") and the player read between them;
    "never nested" is per interjection (one is never started while it runs, which was `_usingObject`, now gone), not "no
    interjection inside another", which would have stopped the fight and the pick-up on the walk to a chest; the doors'
    `_openingDoor` stays the bot's until the `DoorService` of stage 31, as the doors and the way out of a stall (a door, a
    hidden wall, the mercenary, a side step, giving up) are stage 31's and stay inline in the `Walker`, verbatim; the times
    come from the clock's `TimeProvider` (the system's in the bot, so the same) and the lines go through `[LoggerMessage]`
    in the same words. Tests: `WalkerTests` (the walk in words, the runner's order, a skipped one, never inside itself but
    the others run there, one that throws not left running, the four defaults' order, calls and step lines on foot and by
    teleport, the oncoming fought first from 25, travelling only what is worth it unless hemmed in, a hit fought back once,
    a walk where she stands, a walk inside a walk with its own session keeping the outer hit, a new walk forgetting an old
    hit, no path is Stuck, the danger cost, the monsters on the way gone round in the open and fought through in a
    corridor), green. Built and unit-tested only, as this run asked.
    Deferred live check: a `--trail` run of a walk through the Black Marsh (and the Tamoe Highland) with chests, shrines
    and a pack on the way: the pack fought ("N coming at her along the way ahead: fighting them first." where one comes
    head on), the chests opened and their drop picked up ("Opening a ...", one chest at a time, never two in a second), a
    shrine used, the belt refilled, the panel's step lines "walking to ... (picking up)", "(chests and shrines)",
    "(refilling the belt)" as before and named as a player would; a trip by teleport (the Durance or the Flayer Jungle)
    with only shrines taken between hops and "Teleported N times on the way to X: ..." at its end; a walk on a retreat
    keeping off monsters; a stall ("Blocked at X: going round.", a door "Blocked by a ...: opening it.") as before; no
    "Hit while walking" in a new game's first walk; screenshots of a chest, a shrine and the pack; the Idle and Slow lines
    equal to the baseline (no new "Slow: looking for a fight on the way", "picking up on the way", "chests and shrines on
    the way" or "finding the path to" over it).

31. **Stuck chain, doors, warps, seams.** The `IStuckHandler` chain (Door, HiddenWall, MercenaryInWay, Sidestep,
    GiveUp), `DoorService`, `WarpTraveler` + `IWarpObstacleHandler` (933-1097), `SeamCrosser`, `LevelExplorer` and
    `IAreaTransitionWaiter` (WaitWhileIn, WaitForArea).
    *Working:* forwarders. *Verify:* live: the Tower Cellar, the Durance, a lever warp, a hidden wall.
    *Done.* In `D2Dotnet.Automation.Navigation`, each moved verbatim with its comments and log lines: `IStuckHandler` and
    `StuckChain` hold WalkToCore's else-ifs after a step that did not get her on, as `DoorStuckHandler` (100: a closed door
    within 6, "Blocked by a X: opening it."), `HiddenWallStuckHandler` (200: teleported over a wall the map does not show,
    with Teleport and the mana; back at the same wall it is blocked on the map, a third time the Stuck; the spots are the
    session's `OverWalls`, was a local), `MercenaryInWayStuckHandler` (300: straight back for him to follow, its 800 ms
    kept, the spot ahead not blocked; `BackOff` is a public static), `SidestepStuckHandler` (400: the spot ahead blocked,
    a random free side step) and `GiveUpStuckHandler` (1000: the tenth failed step, a screenshot and the Stuck); the
    Walker counts the failure and asks the chain. `DoorService` holds Bot.OpenDoorInWay (`OpenInWay`), the door that blocks
    a walk (`OpenBlocking`), Bot.Fight's door between her and a monster (`OpenBetween`, with `CanTry`), ClosedDoorOnLine,
    the doors that would not open (was `_stuckDoors`) and the door being opened (`Opening`, was `_openingDoor`); the
    walk's seam lost its four door members. `WarpTraveler` holds Bot.TakeWarp (`Take`, with the ways in that failed, was
    `_failedWarps`) and EnterWarp; what is in the way of a warp's click is the `IWarpObstacleHandler`s, tried at the same
    point of each attempt in the same order: `LeverWarpObstacle`, `CoverWarpObstacle` (a trap door or stairs over it, a
    door on it after a click that did nothing), `StandingOnWarpObstacle` and `PortalOverWarpObstacle` (the aim past a town
    portal, `WarpContext.AimAt`). `SeamCrosser` holds CrossSeam (`Cross`), SeamWalkable (`IsWalkable`), MainRegion and
    DistanceToOtherLevel with their caches (the seams that failed, `_failedSeams`, stay the travel's for stage 32).
    `LevelExplorer` holds ExploreLevel (`Explore`), RoomCentre and the spots passed (was `_passed`; the walk's
    `NotePassing` forwards there). `IAreaTransitionWaiter`/`AreaTransitionWaiter` holds WaitWhileIn, WaitForArea and
    WaitWhileLoading, and is injected into `TownPortalService`, `GameSessionManager` and `DeathRecovery` in place of the
    seams' members (`ILegacyTownPortal`, `ILegacySession` and `ILegacyDeath` lost them). What these still borrow from the
    bot is the new seam `Migration.ILegacyNavigation` (the act's map, the retreat flag, UseObject, the click on a unit
    through ClickTargets, ClearAround, Failure, the mercenary's kind and the repairs trip, the last moved out of
    ExploreLevel verbatim as `RepairTripIfDue`), implemented in `Bot.Navigation.cs`, which builds them all; the bot's
    members (EnterWarp, TakeWarp, CrossSeam, SeamWalkable, ExploreLevel, RoomCentre, WaitForArea, WaitWhileLoading,
    ClosedDoorOnLine) forward. Departures, and why: `Try`/`Clear`, not `TryAsync`/`ClearAsync` (stage 28's reason: the
    steps stay synchronous); GiveUp is tried last as planned where the else-if tried it first, which is the same (the
    others act only on every third failure, the tenth is not one, and a handler that clears the failures resets them to
    0); the mercenary and the side step, one if/else block, are two handlers with the lines each said; an obstacle
    handler returns a `WarpObstacleOutcome` (on to the click, the attempt over, through the warp) where the code went on,
    continued or returned, not a bool; "Entering X (the warp at ...)" is said after all the obstacle handlers, so the
    town portal's "aiming at ..., past it" line now comes just before it instead of just after; the times of the waits
    and the exploring come from the clock's `TimeProvider` (the system's in the bot, so the same). Tests:
    `StuckDoorsWarpsTests` (the chain's order; nothing done but every third failure; the tenth gives up with a
    screenshot; a door within 6 opened and said, with `Opening` set meanwhile; a door further off left for the side step;
    no teleport over a wall without the mana and the spot ahead blocked; the mercenary not blocked on the map; backing
    off straight back, else the farthest side; a door on the way opened, one that does not open stuck and not tried
    again, one off the way or open left alone; the door between her and a monster blocking the line; the door on the line
    within 2; the obstacles' order; the lever pulled with its 1.5 s; the cover found, a door on the warp only after a
    failed click; the aim past a portal; the distance to the next level; a seam walkable or walled off; a room's middle;
    the waits: an area reached with its 300 ms, a deadline, a loading screen keeping it going, standing still after a
    click that did nothing, the loading screen's 300 ms then 200 ms), and `WalkerTests` over the default chain, green.
    Built and unit-tested only, as this run asked.
    Deferred live check: a `--trail` run through the Tower Cellar (a door opened on the way: "Opening a X at P.", and
    the stairs down and up taken: "Entering TowerCellarLevelN (the warp at ...)"), the Kurast Sewers (the lever:
    "Pulling the lever at ... that opens the way to SewersLevel2Act3." and the stairs entered after it), a trap door
    (the Ancient Tunnels' or the Lost City's: "Opening the TrappDoor ... over the warp", "Entering ... through the
    TrappDoor"), the Durance of Hate (a hidden wall: "Blocked: teleported over it to ...", and "Back at the same hidden
    wall" if it comes back, never stuck for minutes), a seam crossed on foot (the Cold Plains into the Stony Field, the
    Monastery Gate's "Crossed into ... instead of ..." when it happens), a level explored room by room ("X: room N of M"
    lines, the repairs trip as before), a stall gone round ("Blocked at X: going round.", "Her mercenary is in the way:
    backing off for him to follow." in a doorway) and a door between her and a monster in a fight ("A closed ... is
    between her and ...: opening it."); screenshots of the door, the lever, the warp taken and a stall; the panel's step
    "walking to the way into X" as before; the Idle and Slow lines equal to the baseline (no new WaitForArea,
    WaitWhileIn, EnterWarp or WalkToCore stretch over it).

32. **Traveler.** `Travel` (343-485) becomes `Traveler` + the `ITravelLeg` chain in the same precedence;
    `IWaypointRegistry` over the waypoint store; `UseWaypoint` on `WaypointPanel`.
    *Working:* `Bot.TravelTo` forwards. *Verify:* live: every act's waypoints, Tristram by the Cairn Stones, the
    Canyon, the River of Flame, the Worldstone Keep.
    *Done.* In `D2Dotnet.Automation.Navigation`: `Traveler` holds Bot.TravelTo and Travel's loop (40 hops at most, where
    she stands and where she came into the level read at each hop, "No route from X to Y." when no leg takes her on), and
    the travel flag (was `_travelling`: `Travelling`, set by `TravelTo` and by `AsTraveller()`, which the bot's `GoTo` uses;
    the fight's and the walk's reads forward to it). Each branch of the loop is an `ITravelLeg`, moved verbatim with its
    comments and lines and tried in the same precedence (`Order`): `CrossActLeg` (100: to this act's town, then its
    waypoint to the other act's), `ArcaneSanctuaryLeg` (200: to the Palace Cellar's third level, then its portal),
    `ActivatePassingWaypointLeg` (300: the level's waypoint activated, never ending the hop), `TownPortalHomeLeg` (400: to
    town from more than a level away with 3 scrolls kept), `PortalBackLeg` (500), `WaypointShortcutLeg` (600), `RouteLeg`
    (700: the route over walkable seams and warps, a stuck step home by portal with the warp or seam noted and the portal
    forgotten, `_portalAfterStuck` its own), then the fallbacks when no route leads there: `RedPortalLeg` (800),
    `NoRoutePortalHomeLeg` (810), `WaypointHomeLeg` (820) and `NewGameLeg` (830, the process's one new game). `TravelState`
    is a hop (where to, fight, here, entry, the hop, the act's town, and `TravelFirstTo` for a journey inside it, which was
    the recursive `Travel`). `WaypointTraveler` holds Bot.Waypoints.cs's ActivateWaypointHere, ActivateWaypoint,
    TakeWaypointTowards (its choice `WaypointTowards`, a `WaypointChoice`, asked without acting), UseWaypoint and
    PresetWaypoint. In `World`: `IWaypointRegistry`/`WaypointRegistry` holds what the character has (KnownWaypoints per
    difficulty, HasWaypoint, HasBeenInAct, WaypointsOf, RememberWaypoint and the forgetting) over `IWaypointStore`.
    `NavigationMemory` holds the seams, stuck warps and waypoints that failed her (was `_failedSeams`, `_stuckWarps`,
    `_failedWaypoints`), kept for the run as they were. `TownPortalService` is an `ITownPortalTrips` (the scrolls carried,
    home, back, the portal forgotten) and `WaypointPanel` an `IWaypointMenu` (Choose, CloseIfOpen), so the legs and the
    waypoints depend on those; `ILegacyNavigation` gained `CloseDialog` (the waypoint that did not take her). The bot
    builds them in `Bot.Navigation.cs`; `TravelTo`, `Town`, `ActivateWaypointHere`, `ActivateWaypoint`, `HasWaypoint`,
    `HasBeenInAct`, `WaypointsOf`, `RememberWaypoint` and `UseWaypoint` forward (the private `TakeWarp`, `SeamWalkable`
    and `CrossSeam` forwarders went with their one caller). Departures, and why: `UseWaypoint` is the
    `WaypointTraveler`'s, not `WaypointPanel`'s, because it walks to the waypoint and clicks it (L3 work an L2 panel may
    not do; the panel keeps the menu's clicks); a leg is `bool TryTravel(TravelState)`, not `TryPlan(state, out step)`,
    because a leg may try and fail (a portal home that did not open) and fall through to the next as the code did, which a
    plan cannot say, and the steps stay synchronous (stage 28's reason); the plan's "SpecialEntrance (Arcane Sanctuary,
    Tristram, Canyon)" is only the Arcane Sanctuary's portal, the one entrance the travel had (Tristram's way back is the
    red portal fallback, its way in the quest's Cairn Stones; the Canyon is reached by waypoint or the portal home);
    "Forgetting the X waypoint." is said after the record is saved (the same lines); the fallbacks follow the route leg in
    the chain and run only when it found no route, as before, since the route leg takes every hop it has a route for.
    Tests: `TravelerTests` (the legs' precedence; each hop's legs in order until one takes her on; no hop where she
    stands; no leg is "No route"; 40 hops at most; the hop's state and town; a journey inside a journey; the travel flag
    on while travelling and back after, nested and on a failure; the portal home from more than a level away with 3
    scrolls, not on a retreat, falling through when it does not open; the portal back; a seam no walk crosses noted and
    gone round, on that map only; no route left to the fallbacks; the red portal; the portal home to the waypoints; the one
    new game never from town; the waypoint passed never ending the hop; the waypoint that leaves the fewest levels, none
    that saves fewer than two, a failed one or one leading to a stuck warp skipped, the distance rule out of town, none on
    a retreat; a waypoint used recorded; one that did not take her forgotten, closed and not tried again; no waypoint a
    failure; a waypoint passed activated once; the registry: a town's, memory's and the record's, remembered once and kept,
    forgotten only when on record, per difficulty), green. Built and unit-tested only, as this run asked.
    Deferred live check: a `--trail` run that travels every act's waypoints (a new waypoint activated on the way:
    "Activating the X waypoint.", one taken: "Taking the waypoint to X (N levels from Y, instead of M on foot).") and
    across acts ("X -> LutGholein by waypoint (on to Y, in Act2)."), to town by portal from far ("X -> RogueEncampment by
    town portal.") and back through it, Tristram by the Cairn Stones and out by the red portal ("No way from Tristram to
    ... on foot: taking the red portal."), the Canyon of the Magi (by waypoint, or "No way from X to CanyonOfTheMagi on
    foot: to town by town portal first."), the Arcane Sanctuary's portal from the Palace Cellar, the River of Flame and the
    Worldstone Keep; a stuck step home by portal ("... To town by town portal, and on by waypoint.") going round another
    way and not back through that portal; the walk past low monsters while travelling as before (the travel flag); the
    panel naming the waypoint and the way as a player would; screenshots of each act's waypoint, Tristram, the Canyon and
    the Keep; the Idle and Slow lines equal to the baseline (no new stretch in UseWaypoint, TravelTo or WaitForArea).

33. **Interaction and loot.** `ObjectInteractor` (UseObject), `NpcInteractor` (TalkTo, OpenDialog, CloseDialog),
    `Cinematics`, `LootCollector` + `DefaultPickupPolicy` (IsWanted, now pure: its selling-trip side effect becomes a
    `NeedTown` raised by `TownTripCheck` at the same moment), `ShrineUser` and quest item recovery.
    *Working:* the golden `IsWanted` tests are equal. *Verify:* live: talk to every Act 1 NPC, a selling trip
    triggered by loot, a quest item picked up.
    *Done.* In `D2Dotnet.Automation.Interaction`: `ObjectInteractor` holds Bot.UseObject and PresetPosition;
    `NpcInteractor` TalkTo, OpenDialog and CloseDialog (the NPC's town the facts' `TownNpcs.NpcTown`, which was
    Bot.NpcTowns; the journey there the `Traveler`'s); `Cinematics` Bot.WaitThroughCinematic, TravelEastQuest's Space
    presses after Tyrael's portal (`SkipArrival`) and TheEnd's Esc (`SkipEnd`); `LootCollector` PickUpNearby,
    RecoverQuestItems (the quest item recovery), IgnoreItem (`Ignore`, with `Ignored`) and QuestItems, with the items left
    for good and the tries at each (were `_unreachableItems`, `_pickTries`) and `PickupReach`; `ShrineUser`
    UseNearbyObjects with the objects used (`_usedObjects`), `ObjectReach` and `ShrineReach`. All moved verbatim with their
    comments and lines; the times are the clock's `TimeProvider` (the system's in the bot, so the same). `IsWanted` is
    `DefaultPickupPolicy`, an `IPickupPolicy` (`Decide(Item, PickupContext) -> PickupDecision`: `Take`, `Leave`, or
    `NeedsRoom` for a valuable find with no room), pure: the selling trip it started is `Town.TownTripCheck.NoRoomFor`,
    which `LootCollector.IsWanted` asks at that same moment when the policy says NeedsRoom (with `_nextSellingTrip`; the
    trip itself, Bot.SellingTrip, moved there too, and throws the `NeedTownException` as before when she cannot go and come
    back). `TownTripCheck` also holds the repairs trip of an exploring walk (`RepairTripIfDue`, with `_nextRepairTrip`) and
    the trip for something broken (Bot.GoRepairWhenBroken as `RepairWhenBroken`, with `_nextBrokenCheck` and
    `_brokenSentToTown`). In `Items`: `InventoryRoom` holds the room the policy asks (TownChores.FreeCellsOf, HasReserve,
    FitsKeepingReserve, Fits and the reserve's 2 by 4; Shop.LootRoom and FitsColumn; the SampleBot's forward). What they
    still borrow from the bot is the new seam `ILegacyInteraction` (what an item is worth and whether it is worn, the
    loose scrolls, the belt's layout, the no-potion rule, MakeRoomFor, IsImmune, the selling visit, RepairsAffordable and
    Proof), implemented in `Bot.Interaction.cs`, which builds them; the bot's members forward. Departures, and why: the
    doors, warps, waypoints and town portals (stages 27 to 32) still reach the object click through their seams'
    `UseObject`, the waypoints the dialog's close through `ILegacyNavigation.CloseDialog`, the walk the pick-up and the
    shrines through `ILegacyWalk`, and the NPC menu (L2) the dialog through `ILegacyNpcDialog`: each is a cycle (the walk
    opens doors and the object click walks; the NPCs travel and the travel closes dialogs; the walk picks up and the
    pick-up walks; a panel may not call up into L3), which the bot's lazy members break by forwarding at the call, so
    those seam members now forward to the library and stay until the composition root builds the parts (a `Lazy` or a
    factory there); `ShrineUser.Helps` is the shrine table as a static, asked per shrine with the same read of her (it was
    a local function over one read); `PickupContext` holds her, what she carries and her mercenary, and the policy asks
    the no-potion rule and the belt's layout of the seam, as the code read them at that point; the golden `IsWanted` and
    `MakeRoomFor` tests set the `TownTripCheck`'s `_nextSellingTrip` and read the `LootCollector`'s `Ignored` (the answers
    unchanged). Tests: `InteractionTests` (the room and the belt's columns; the policy: gold while worth it, what is worth
    it asked with her gold carried and stashed and the gear of both, a loose scroll left, the block kept free and taken
    only by a valuable or a big item, a small one in any cell once the block is gone, NeedsRoom for a valuable find with
    no room, gold farming's plain gear, a potion into the belt or up to the reserve, one beyond its kind's columns left;
    the town trips: to sell and back once in five minutes, none on a retreat or without a scroll, a town errand when the
    portal fails either way, gold farming's every time, none from town, repairs with the gold once in ten minutes,
    something broken once per item and not from town; the pick-up: quest items first then the nearest, nothing with a
    monster close she can hurt, three tries then left for good and a quest item never, gold's plain low click, an
    ignored item never, a full find sold on the way, quest items lying about recovered; the objects: clicked through
    memory and waited for, none in sight a failure, the one asked for of two, the preset; the NPCs: the dialog opened by
    the click and closed with Escape, one that never opens a failure with a screenshot each try, a quest speech enough
    when asked, Escape three times at most; the cinematics: Space every three seconds until there, none over the loading
    screen, a timeout, the seven Spaces of an arrival; the shrines that help, an experience shrine first and each object
    used once, chests only when quiet and locked ones with a key, nothing on a retreat), green; the golden `IsWanted` and
    `MakeRoomFor` tests equal. Built and unit-tested only, as this run asked.
    Deferred live check: a `--trail` run that talks to every Act 1 NPC (Akara, Kashya, Charsi, Gheed, Warriv, Cain:
    "X: attempt 0, at ...", no "Could not open X's dialog."), an NPC of another act's town ("X lives in Y: going there
    first."), a quest speech let run (Akara after the Den, "the click began their speech"); a selling trip started by
    loot ("No room for the Rare X: to town to sell, and back by the portal." then "Back in X after selling: picking up
    on.", the item picked up after), a quest item picked up (the Scroll of Inifuss or the Horadric Malus, "Picked up
    X."), one dropped for room and recovered ("The X lies at ...: picking it up."); chests opened and their drop picked
    up, a shrine used ("Using a X Shrine."), none on a retreat; the repairs trip ("Equipment is nearly broken ...") and a
    broken item's trip once; an act's closing cinematic skipped (Warriv east, Tyrael's portal) and the end's Esc; the
    panel's step ("... (picking up X)", "opening X's dialog, attempt N") as a player would read it; screenshots of an NPC
    dialog, the selling trip in town and the find picked up after it, a chest's drop, a shrine; the Idle and Slow lines
    equal to the baseline (no new stretch in OpenDialog, UseObject, PickUpNearby or WaitThroughCinematic).

34. **Combat I.** `MonsterQueries`, `ThreatTracker` (4301-4356), `HazardService` (ground fire, lightning, rays),
    `AreaClearer` (FightNearby) + `SummonersFirstSelector`, `RangedPositioning` (WayToClearShot, CastRange,
    MissileHalfWidth) and `MonsterMotionTracker`.
    *Working:* forwarders. *Verify:* live: a clear of the Cold Plains; a fire-enchanted pack.
    *Done.* In `World`: `MonsterQueries` holds Bot.Monsters.cs's Enemies, LowExperienceGap, DrainsMana, AttackUsesMana,
    GivesExperience, ShocksWhenHit, IsImmune, IsDeadly, DeadlyBelowLevel, Resistance, SummonerReach, IsSummoner and
    InTheWay; `ThreatTracker` Bot.Oncoming (with `OncomingRange` and `_lastSeenAt`) and Bot.MonsterToFight (the grid the
    bot last made, `_grid`, as before, not a new one; the missile's half width given by the composition, as L1 may not
    use L3's `RangedPositioning`); `TargetBlacklist` the monsters given up on (`_givenUp`, GivenUp) and the kinds left
    alone after three unhurt give-ups (`_unhurtGiveUps`, Hopeless), whose writes in Bot.Fight are `GiveUp`,
    `NoteUnhurt` and `NoteKilled` (section 8.3 placed it here; this stage moved it, as FightNearby and the threats ask
    it). In `Combat`: `HazardService` the fire on the ground (`OwnFire`, now a frozen set with the same names and
    comparer, `_fireSeen`, GroundFire, InFire), the rays (`FromRay`), StepOutOfFire and DodgeLightning (with
    `_lastLightningDodge`), the way out the movement's Escape as before; `RangedPositioning` WayToClearShot, `CastRange`
    and `MissileHalfWidth`; `AreaClearer` FightNearby, its choice of the next monster an `ITargetSelector`,
    `SummonersFirstSelector` (summoners, then mana drainers for a spell, then a clear line, then the nearest: the same
    order); `MonsterMotionTracker` ClassCombat's `_seen`, Observe and StandsStill (ClassCombat holds one, so
    `new ClassCombat()` still stands alone); `TooDangerousException` the SampleBot's TooDangerous (a plain exception as
    it was, not an interrupt; the SampleBot's name is a global alias). All moved verbatim with their comments; the
    times are the clock's `TimeProvider` (the system's in the bot, so the same). What they still borrow from the bot is
    the new seam `ILegacyCombat` (her read, the act's map and the one held, `_act`, the grid and the one held, the
    retreat, the travel flag and the walk under way, the class's CanHurt and the fight of one monster, Bot.Fight),
    implemented in `Bot.Combat.cs`, which builds them; the bot's members forward. Departures, and why: `ITargetSelector`
    takes her and the grid (`Next(MainPlayer, MapGrid, candidates)`) until stage 35's `FightContext` holds them, and
    `RangedPositioning` is not yet an `IPositioning` (that takes the `FightContext` too); the earlier seams' combat
    members (`ILegacyWalk.Oncoming`, `IsImmune`, `GivenUp`, `Hopeless`, `GivesExperience`, `FightNearby`,
    `MonsterToFight`, `OncomingRange`; `ILegacyTownPortal.FightNearby`, `GroundFire`, `InFire`, `MissileHalfWidth`;
    `ILegacyInteraction.IsImmune`) stay and forward through the bot to the library, as the stage-33 seams did, until
    the composition root builds the parts (taking them out now would rebuild the walk's, the portal's and the pick-up's
    fakes for no change in behaviour). Tests: `CombatTests` (the enemies in range nearest first without the freed
    barbarians, the dead and the NPCs; a trapped soul immune without asking the attack; lightning enchanted deadly; the
    attack's mana; the monster in the way; a minute given up, three unhurt give-ups hopeless in that area and not a
    unique's, a kill clearing it; oncoming ahead and close, further once it moved towards her and not when it walks
    away, near the path ahead; a monster to fight in range, not an immune one or one behind a wall; enemy fire seen and
    her own not (another class's is), each kind logged once; out of the fire to a spot five off; lightning dodged off a
    boss's line at most every 0.6 s; the ray and the fire's reach; the clear shot in range with the line free, and past
    Normal further from the pack; a monster standing still after 0.4 s; too dangerous below level 13; nothing to fight
    leaves the step; and with the game's tables: summoners first and from further, each fought once a round, bosses
    30 s and plain ones 12, the mana drainer before a nearer monster for a spell, a clear line before a blocked one, the
    given up, hopeless, immune and unworthy left), green; the golden ClassCombat decisions and the walk's tests equal.
    Built and unit-tested only, as this run asked.
    Deferred live check: a `--trail` run that clears the Cold Plains (FightNearby: "X N: killed after ...", the step
    "... (looking for a fight)" back to the walk's after each clear, summoners such as Fallen Shamans fought first, and
    no Slow or Idle stretch new against the baseline), a monster coming at her on the way fought first ("N coming at her
    along the way ahead: fighting them first."), a fire-enchanted pack whose fire on the ground she steps out of
    ("Fire on the ground: ...", "Standing in fire at ...: out to ...") and a lightning enchanted one dodged ("Lightning at
    her (...): out of its way to ...") or left below level 13 ("... too dangerous below level 13."), a monster given up
    on and left for a minute ("gave up on X" screenshot), and the Meteor still cast only at a pack standing still; the
    panel's step ("out of the fire", "out of the lightning", "fighting X") as a player would read it; screenshots of the
    clear, the fire stepped out of and the kill.

35. **Combat II: the fight loop, first half.** `FightEngine` + `FightContext`/`FightSession`, and the tactics
    LightningDodge, FireStep, CurseEvasion, SummonerPriority, BossKite, DiabloBeamDodge and AvoidRetaliation, one per
    commit. The rest of the old loop runs as one `LegacyFightTail` tactic.
    *Working:* golden tests over recorded fights assert that the same rule fires on the same tick. *Verify:* live:
    Blood Raven, a lightning-enchanted unique, a curse.
    *Done.* In `Combat`: `FightEngine` is Bot.Fight, moved verbatim with its comments: the opening (the step, the
    reason, the picture and line of a notable one), the checks each tick that end the fight (no time left, no attack
    4 s in or for 4 s later, the target killed or lost), the survival check and the mercenary's kind at each tick, and
    the closing (the give-up left for a minute with its screenshot, three unhurt give-ups, a kill clearing the kind, the
    closing line). The loop's locals are a `FightSession` made by the call; a tick's reads are a `FightContext` (her,
    the target, the grid made at the first ask: the old loop made it after the immunity check, and no tactic before
    asks it). Each rule of the loop's body is an `IFightTactic` asked in `Order`, the first that handles the tick ends
    it (the old `continue`), one that ends the fight gives the outcome (`TacticResult.End`, the old `break`):
    `LightningDodge` (100), `FireStep` (200), `ImmuneTarget` (300), `CurseEvasion` (400, with the bot's
    `_cursedSince`, kept across fights as it was), `SummonerPriority` (500), `BossKite` (600), `DiabloBeamDodge` (700,
    reading `VitalsHistory`) and `AvoidRetaliation` (800), one commit each. The rest of the old loop, from the monster
    pressing her on, is the SampleBot's `LegacyFightTail` (order 10 000, nested in `Bot`, moved as it was: each
    `continue` is `Handled`, each `break` an `End`, the locals the session's); stage 36 splits it. `_modesSeen` is the
    session's `ModesSeen`. What the engine and tactics borrow from the bot is the new seam `ILegacyFight` (CanCast,
    TeleportTo, MoveTo, Proof, Screenshot, DrinkIfNeeded, CheckMercenaryKind, the skill the class chose last), built in
    `Bot.Combat.cs` (`Bot.Fights`); Bot.Fight forwards to the engine. Departures, and why: the tactics are synchronous
    (`Try`, not `TryAsync`), like every step round them since stage 28; `AppliesTo(CharacterProfile)` is left out
    until the profiles exist (stage 40), as every tactic applies to the one class played; `ImmuneTarget` is a tactic
    the plan did not name, because the old loop ended the fight there, between the fire and the curse, and a rule of
    the chain keeps it in the same place; `ILegacyCombat.Fight` stays (the bot forwards it to the engine), as the
    clear of an area asks it through the seam until the composition root hands the clear its engine. The golden test
    was written from the moved tactics, not before the move: the old loop could not run one tick at a time without
    acting, so `FightEngineTests` pins each rule against the old conditions (its limits, spots and lines) and
    `FightTacticsGoldenTests` (`FightTactics.txt`) pins which rule handles the first tick at the four monsters nearest
    her in each recorded fight (as recorded, and cursed by Amplify Damage), with the moves it asks for, for stage 36's
    split to keep. `SkillTraitsTests` reads `OwnFire` where stage 34 put it. Green with the Architecture tests; the
    golden `Teleport_decisions` test still calls Bot's `NextTeleport`, which stage 28 moved (a failure from before this
    stage). Built and unit-tested only, as this run asked.
    Deferred live check: a `--trail` run with fights of each moved rule, the log's "X N: killed after ..." lines and the
    Idle and Slow lines no worse than the baseline: Blood Raven (a boss within 7 moved away from: "BloodRaven at ...:
    walking to ..." or "teleported to ...", the step "fighting BloodRaven N (away from the boss)"; her zombies in the
    line handled by the rest of the loop as before; screenshots of the start, mid-fight and the kill), a
    lightning-enchanted unique or a scarab pack ("throws lightning when hit: stepping off to ..." or "... cannot get off
    it (pinned by others): fighting from here."; a charged bolt dodged), a curse in Act 4 ("Cursed (AmplifyDamage) with N
    monsters within 14: teleporting away until it wears off.", "waiting out ...", "The curse has worn off after N s"),
    a summoner left for ("left for a summoner" then the shaman fought), fire stepped out of in a fight, and an immune
    monster ended at once ("immune to every attack"); the panel's step as a player would read it; nothing that fought
    before now gives up sooner (compare the attacks and outcomes per kill with a run before stage 35).

36. **Combat III: the rest and the attack.** PressingAttacker, DoorOnLine, LineOfSight, Approach, Kite, ClearLine,
    NoDamageReposition and CasterMeleeGiveUp; `ICombat` becomes `IAttackStrategy` with `ClassCombat` as
    `SkillTableAttack` (the Sorceress table unchanged), and `SorceressMeteorTactics` + `IPackOpener`; `Boss.Fight`
    becomes `BossFighter` + `PlainBossTactic` and `PortalFirstBossTactic`.
    *Working:* golden tests equal. *Verify:* live: Andariel, Duriel (portal first), the Council, plus one forced
    exit at low life; screenshots along the way.
    *Done.* In `Combat`: the rest of the old loop (stage 35's `LegacyFightTail`) is split into tactics, moved verbatim
    with their comments, in the old order: `PressingAttacker` (900), `DoorOnLine` (1000), `LineOfSight` (1100),
    `Approach` (1200), `Kite` (1300), `ArmsLengthAttacker` (1350), `ClearLine` (1400), `NoDamageReposition` (1500),
    `CasterMeleeGiveUp` (1600) and `AttackTarget` (1700, "the chain ends with IAttackStrategy"); each `continue` is
    `Handled`, each `break` an `End` with its outcome, the locals the `FightSession`'s. `ICombat` is `IAttackStrategy`
    (without the Bot parameter and without MeteorAt), `ClassCombat` its `SkillTableAttack` (the Sorceress table
    unchanged), the Meteor's rules (MeteorFits, at her feet, at the mercenary's pack, at a spot) `SorceressMeteorTactics`,
    which is also the walk's `IPackOpener` (`NoPackOpener` the default); `Bot.LastFlinch`/`FlinchedLately` is
    `FlinchWatch`, noted by the attack's burst and asked by `Kite`. What the attack still borrows from the bot is the new
    seam `ILegacyAttack` (the aim and its height, the hover held for a burst, a skill's mana cost, the skill key that did
    not select). `Boss.Fight` is `BossFighter`, asking its `IBossTactic`s highest `Priority` first: `PlainBossTactic`
    (the loop as it was) and `PortalFirstBossTactic` (in an act boss's level, `Bot.HitAndRun`: the same loop with the
    town portal opened where the boss is first seen; `CanUse` asked when the fight begins, before any move, where the old
    loop asked it at the first sight, which is the same moment). The SampleBot builds them all in `Bot.Combat.cs`
    (`Bot.Combat`, `Bot.PackOpener`, `Bot.Fights`, `Bot.Bosses`); `ClassCombat` and `Boss.Fight` stay as one-line
    forwarders. Departures, and why: synchronous (`Attack`, `Fight`, not the async forms), like every step round them;
    `IAttackStrategy.Choose` gives the skill (null for the staff), not an `AttackChoice`, and its members take her as
    read, not a `FightContext`, as the clear of an area and the walk ask them outside a fight; `SorceressMeteorTactics`
    is a hook of `SkillTableAttack` (`IAttackTactics`: `Allows`, `BeforeAttack`) rather than a decorator round it,
    because the Meteor's rule acts inside the choice, before the pack's and the weak target's picks; `ArmsLengthAttacker`
    is a tactic the plan did not name (the old loop hit the one at arm's length there, after the step back and before the
    line); the closed door `DoorOnLine` finds is the tick's (`FightContext.ClosedDoor`), as a door it cannot try still
    blocks the line for `LineOfSight`, as the old loop's local did; `BossContext` holds the boss's test and name, not a
    `Monster`, as the loop finds the boss itself (and again after losing it); the boss fight's outcome is the old bool.
    Tests: `FightEngineTests.Rest.cs` pins each split rule against the old conditions (the one pressing her hit first,
    not an immune one; a door on the line opened, one that did not open blocking the line; a door beside her once moves
    got no shot; a wall walked round for a clear shot, no way round ending the fight; closer to casting range, then a
    teleport, then given up, never into a crowd or beside a champion; a step back from two at arm's length, not from one
    at good health, once a second and a half, and none after one that got her nowhere; past one in the line four times,
    then it hit; a hurt target's fight put off, eight casts that did not hurt moving her; the staff not taken among
    others past Normal; the attack on the target with its counts), the attack (the table's strongest skill with points,
    a resisted one not, the staff at an immune one; the Meteor held back at one on the move, cast at a pack standing still
    and where she lands, not at a few points), the flinch, and the boss fight (the highest usable tactic, the portal's in
    an act boss's level; a boss fought until dead, an immune one left with `false`). The golden `FightTactics.txt` is
    equal (the rest standing in for the split rules); `FightTacticsSplit.txt` pins the same ticks run by the whole chain
    as the bot builds it, the attacks (with the skill the bot's attack would choose) and a door's opening kept, written
    from the moved tactics as stage 35's was; `ClassCombat.txt` is equal through the bot's `Combat`; `SkillTraitsTests`
    reads the tables where they moved. Green with the Architecture tests (the golden `Teleport_decisions` failure is from
    before stage 35). Built and unit-tested only, as this run asked.
    Deferred live check: a `--trail` run that fights Andariel ("Andariel found." and its picture, the fight's "Andariel
    N: killed after ..." with "with <skill>", the boss stepped back from and kited, screenshots of the start, mid-fight
    and the kill), Duriel and the High Council with the portal first ("A town portal standing for the fight with
    Duriel.", the portal seen standing in a screenshot), one forced exit at low life through that portal and back with
    the boss still hurt; in ordinary fights each split rule seen at least once in the log or on the panel (the one at arm's
    length hit first, "A closed X ... is between her and Y: opening it.", "fighting X N (to a clear shot)" / "(round the
    wall)", "(closer, out of range)" and "Could not get closer to X", "Stepped back from ... this fight.", "X is in the
    way of Y: moving N steps for a clear shot.", "N attacks did not hurt X: moving closer.", "no skill of hers hurts it
    ... not with the staff, left alone." in Nightmare); the Meteor at a pack where a teleport lands, at her own feet and at
    the mercenary's pack ("Meteor at her own feet: ...", "Meteor at the mercenary's pack: ..."), and only at a pack
    standing still; no new "Slow attack start" lines; the attacks and outcomes per kill no worse than a run before stage
    35, and the Idle and Slow lines no worse than the baseline.

37. **Town I: the pipeline.** `TownRoutine` + `ITownTask`, each task wrapping today's TownChores method;
    `TownVisitProfile` Full, Quick and Selling in exactly TownChores.Run's order. The 9 TownChores statics become task
    state (section 8).
    *Working:* `new TownChores(bot).Run()` at its six call sites becomes `TownRoutine.RunAsync`. *Verify:* a golden
    test lists the tasks run for recorded town contexts; live: a full visit in each act's town.
    *Done.* In `Activities`: `ITownTask` (`Name`, `ShouldRun(TownContext, out reason)`, `Run`), `TownTaskResult`
    (`Skipped`, `Done`, `Changed`), `TownContext` (the profile, the state, the steps as they went), `TownStep` (the task,
    the reason the panel shows while it runs, the follow-ups `IfChanged`), `TownVisitProfile` `Full`, `Quick` and
    `Selling` (with `TownTaskNames`) in exactly TownChores.Run's and SellingVisit's order and reasons, and `TownRoutine`,
    which runs a profile's steps in order, each within its reason, the follow-ups of a step whose task changed something
    (the old `if (WearSetGroup()) WearUpgrades();`, the purchases' `WearUpgrades(); GearMercenary();`), nothing out of town
    (but the selling visit, made wherever she is, as it was), the full visit in place of the quick one with her corpse in
    town, and the visit's close whatever happened (the old finally) through the new seam `ILegacyTown` (`InTown`,
    `CorpseInTown`, `EndVisit`). The SampleBot's `TownTasks.cs` holds the tasks, each wrapping today's TownChores method
    (or the call Run made: the stash's, the cube's, the shop's), the old ifs before a call their `ShouldRun`; the pieces of
    Run that were no method (her corpse picked up, what she carries logged, the quick visit's announcement, the broken
    item and the short belt, the leftovers identified and sold, the close) are TownChores methods now, moved verbatim.
    The 9 statics are task state: `RepairTask.NoRepairUntil` and `FailedWithGold` (was `RepairFailedWithGold`, read by
    the retreat), `HireMercenaryTask.NoHireUntil`, `InspectShopsTask.LookedOverIn`, `HuntBasesTask.NextHunt`, and the
    routine's `TownVisitState` (`RightMercenaryKind`, `MercenaryBesideSince`, `NextHireEntry`, `MercenaryDead`, read by
    the shop and written by the survival check). `_refusedByMercenary`, `_refusedKinds` and `_whyLogged` stay statics
    for stage 39 (MercenaryService, the item formatter). The six call sites call `Bot.VisitTown(profile, ui)`
    (`TownTasks.Visit`, one TownChores per visit, its `_mercenaryWantsGold` the visit's as it was, with the GameUi the
    caller gave, as before); `TownChores.Run` and `SellingVisit` stay as one-line forwarders. Departures, and why:
    synchronous (`Run`, not `RunAsync`), like every step round it; no `ITownTask.Order`, because the old visit runs some
    tasks more than once (the repair before spending and after it, the upgrades worn after each purchase, the belt, the
    keys, the sale), so a profile is the sequence of steps naming their tasks; the state keeps the statics' lifetime (the
    process: one bot, one `TownTasks`), the game scope of section 8.3 waiting for stage 40; `TownVisitState` also holds the
    mercenary's kind and death, as they are reset together with `_besideSince`. Tests: `TownRoutineTests` (the order and
    reasons, a skipped task's reason, the follow-ups within the step's reason, nothing out of town, the selling visit
    anywhere, the quick visit made full with her corpse in town, the close after a throw, a missing task refused before
    anything runs, the three default profiles step by step); the golden `TownVisits.txt` lists, at each recorded town
    moment (as recorded, with her corpse in town, out of town), the steps of the full (nothing changing, everything
    changing), quick and selling visits run by the bot's own tasks over the replayed game, their work not done, with the
    reason shown while each runs and why a skipped one was skipped. Built and unit-tested only, as this run asked.
    Deferred live check: a `--trail` run with a full town visit in each act's town (Rogue Encampment, Lut Gholein, Kurast
    Docks, the Pandemonium Fortress, Harrogath): the log's lines in the old order ("Carrying (...)", identify, the
    stash's upgrades, "Durability: ..." and "Repaired at X", the mercenary geared, the runes cubed, the treasures stashed,
    the sale, the purchases, "Inventory packed", the gold stashed last), the panel's reasons as before ("worn items lose
    durability: ...", "loot of no use to her: ..."), a screenshot at the visit's start and end in each town; one quick
    visit after a hit-and-run fight ("A quick town visit: the belt refilled, then back to the fight.", a broken item
    repaired when there is one) and one selling trip through the portal and back; the mercenary's kind judged in the field
    ("The mercenary is X (states ...)") and a dead one resurrected; a failed repair not tried again for 30 minutes and no
    retreat for repairs with no more gold than at the failure; no visit that leaves a dialog or panel open or an item on
    the cursor, and the Idle and Slow lines in town no worse than the baseline.

38. **Town II: services.** `ShopService` + `RestockService` + `ProfileRestockPlan` (Shop.cs 243-607 and the belt
    layout), `StashService`, `GoldService`, `RepairService`, `IdentifyService`, `HoradricCube` (QuestsAct3.cs:626,
    used by RuneUpgrades, Shop and Program) and `CubeUpgrades` (RuneUpgrades.Run).
    *Working:* the tasks call the services. *Verify:* live: restock, repair, identify, a rune upgrade in the cube.
    *Done.* In `Town`, moved verbatim with their comments: `ShopService` (Shop.cs's purse, trade, `Buy` with the repair
    reserve, `BuyThis`, the goods and the potion shop over the VendorPanel, the bot's or one over a visit's GameUi; the
    sellers of potions, scrolls and keys and the smith), `IRestockPlan` with `ProfileRestockPlan` (PotionsWanted,
    ManaMissing, Antidotes, Thawings, BeltLayout, Surplus, the rejuvenations carried and wanted, the numbers 6/14/4/6/3;
    the caster predicate is `UsesMana` until the profile's at stage 42), `RestockService` (BuyPotions with its tabs and
    the Trade row's fallback, BuyScrolls, BuyKeysAtKeyVendor, BuyKeys, CubeRejuvenations), `StashService` (StashPanel.cs's
    TakeUpgrades, Take, StoreTreasures, StoreStacked, Open, FreePlace, SwapOutWorse; the statics `_summarized` and
    `ToSell` its state), `GoldService` (StashGold with `CarryFloat`, WithdrawGold, WithdrawForPotions), `RepairService`
    (TownChores.Repair with its button; `NoRepairUntil` and `FailedWithGold`, stage 37's RepairTask state, now its own,
    the task forwarding to it), `IdentifyService` (Identify, the Cains, `CainIn`), `HoradricCube` (QuestsAct3.cs's
    Transmute and EmptyCube) and `CubeUpgrades` (RuneUpgrades: Run, Next, StashFreeCells, Reserve, FullBelow). The
    SampleBot builds them in `Bot.TownServices.cs` (`Bot.Shops`, `RestockPlan`, `Restock`, `Stash`, `Gold`, `Repairs`,
    `Identifier`, `Cube`, `CubeUpgrades`); the town tasks call them with the visit's GameUi; Shop, StashPanel,
    RuneUpgrades, HoradricCube and TownChores' StashGold, WithdrawGold, WithdrawForPotions, Repair, Identify and CainIn
    stay as one-line forwarders (the static field `StashPanel.ToSell` could not forward: its one reader, the sale, reads
    `Bot.Stash.ToSell`). What they still borrow is the new seam `ILegacyTownServices` (the player and town, gold
    farming's NoPotions, what she carries, the dialog's and panels' close and the chores' close that stows the cursor's
    item, the cursor, the object click, the room made and the pickups, the durability, whether the mercenary is dead,
    the sale of loot to the smith, Failure and Proof); what the stash asks of the item rules is the seam `ILegacyItems`
    (stage 39's GearEvaluator and IStashPolicy). Departures, and why: synchronous (`Run`-style void members, not async),
    like the steps round them; `IRestockPlan` asks the old questions, not `Lines(TownContext)`, because the old purchase
    interleaves its buys with the gold and room left after each (a `RestockLine` form is a behaviour change of its own),
    and `TownContext` is L4, above the L3 services; the services that clicked through a visit's own GameUi take it as a
    parameter (`BuyPotions(ui)`, `Repair(ui)`, `Identify(ui)`, the gold's), as the old per-visit TownChores held it; the
    old repair gate and StashGold's two checks are named (`RepairService.Wanted`, `GoldService.Movement`,
    `NeededForPurchases`) so the tests can pin them, the same conditions; the waits are the game clock's (the bot's
    Clock, as before) and the times its TimeProvider (the system's in the bot); the log lines go through [LoggerMessage]
    in the same words. Tests: `TownServicesTests` (the belt's layout for each class and with Andariel or Duriel ahead,
    the antidotes and thawings, the spares the loot room leaves, the mana missing and not while gold farming or poor, the
    surplus column, a rejuvenation to make, the old numbers through Shop's forwarders, the gold moved at the stash and
    the gold a purchase needs, the repair gate, the next rune upgrade with the reserve and the skipped, the stash's free
    cells and free place, what is identified, Cain's towns, the sellers, the seams on the bot); the golden
    `DecisionGoldenTests` (Shop.BeltLayout, now the plan's), `PureFactsGoldenTests` (RuneUpgrades.Next, now
    CubeUpgrades'), `ItemGridGoldenTests` (StashPanel.FreePlace, now the StashService's) and `TownNpcsTests` (the Cains,
    read in IdentifyService) are equal. Green with the Architecture tests. Built and unit-tested only, as this run asked.
    Deferred live check: a `--trail` run with full town visits in at least two acts' towns: the restock ("Bought N ...",
    the belt filled healing first and mana last, "Keys: a -> b" at Hratli in Act 3, the tomes' scrolls at Drognan in Act
    2, antidotes with Andariel ahead and thawings once Duriel is next), a repair ("Durability: ..." then "Repaired at
    <smith> (lowest durability was N%)", gold taken out of the stash first when short, the loot sold to the smith and the
    repair tried again when the gold ran short; a failed repair not retried for 30 minutes), identifying at Deckard Cain
    ("Identified N items at Deckard Cain: ...") and with the tome in Act 1 before he is freed, the stash ("Stashed the
    <quality> <item>: of no use now, never sold.", runes and gems on their tabs, "Took the ... from the stash: of use
    now"), the gold ("Stashed N gold (stash: M)" over 12,000 carried, "Took N gold out of the stash" below it), a
    rejuvenation made in the cube ("The Horadric Cube: ... into a RejuvenationPotion.") and, with the stash full, a rune
    upgrade ("The stash is full (N cells free): runes and gems combined in the cube." and "Combined runes and gems in the
    cube N times"); screenshots of the shop, the smith's repair, the stash and the cube at work; no dialog, panel or item
    on the cursor left after a visit, and the Idle and Slow lines in town no worse than the baseline.

39. **Items and mercenary.** `GearEvaluator` (GearValue + ItemRules scoring), `GearStrengthGoal`, the keep, sell and
    stash policies, `MercenaryService` (KindFor, hire, gear, refused sets), and `RunewordPlanner` + `RunewordCrafter`
    + `BaseHunter`. Then one `behaviour:` commit: the refused unit-id sets live in the game scope (cleared each game).
    *Working:* the golden item tests are equal. *Verify:* live: a runeword made, the mercenary hired and geared, a
    Countess run; the "why kept" log lines compared with the baseline.
    **Done.** `Items.GearEvaluator` (implementing `IItemEvaluator`) is ItemRules' instance rules moved verbatim (SlotOf,
    CanWear, IsForClass, NeedsOf, Score, Gain, ValueOf, SetBonus, GainOf, SetGroup, IsWorthPickingUp, the mercenary's
    slot, wear, score and upgrade, IsUpgrade, Replaces; `IsBase` named, the old private check); its Strength check and
    `StrengthWanted` are `GearStrengthGoal`'s (`Consider`, asked first by IsUpgrade as before; CharacterBuild.StrengthFor
    reads it through `Bot.Items.StrengthWanted`); the static keep rules (IsBroken, IsSupply, TomeOf, IsLooseScroll,
    IsKept, IsTreasure, IsRune) are `KeepPolicy`'s; IsToSell, IsCharm, IsGoodCharm and SellingBelowGold `SellPolicy`'s;
    the SampleBot's `Slot` enum is `GearSlot` (aliased as Slot in the SampleBot). The stash's questions (the seam
    `ILegacyItems`, gone) are `IStashPolicy`, answered by `GearStashPolicy` over the gear rules. Runewords.cs is
    `RunewordPlanner` (its Plan `RunewordPlan`, its CountessPlan `CountessRunewordPlan`, the same ToString; the socket
    file an injected `ISocketCountStore`, so Sockets and RememberSockets are instance members) and `RunewordCrafter`
    (MakeAll, Make; a base the rune did not go into is the planner's `Refuse`). TownChores' InspectShops and HuntBases are
    `BaseHunter`'s, with the tasks' `LookedOverIn` and `NextHunt`; its mercenary is `Town.MercenaryService` (KindFor,
    IsKind, CheckMercenaryKind, the hire with the resurrection and Greiz's list, HireWithSaleGold, GearMercenary, the
    refused sets and the HireMercenary task's `NoHireUntil`). TownVisitState's mercenary members are the L3
    `Town.MercenaryState`'s (TownVisitState is one, so the routine and the service share the object). What the mercenary
    and the base hunt still borrow is the new seam `ILegacyMercenary` (TravelTo, HasBeenInAct, the difficulty and the
    game's seed, gold farming asked for, the chores' stow of the cursor's item). The SampleBot builds them (`Bot.Items`,
    `Selling`, `StashPolicy`, `Runewords`, `RunewordCrafter`, `BaseHunter`, `Mercenaries`); ItemRules' statics,
    TownChores' members and the tasks' state are one-line forwarders until stage 69. The `behaviour:` commit: the items
    refused by unit id (the mercenary's, the runeword bases') and the carried gear whose reason for not being sold was
    logged (`_whyLogged`, now `SellPolicy.ExplainOnce`) are forgotten after entering each new game (the three are
    `IGameLifecycleHandler`s, order 0, with the portal); the kinds the mercenary refused at his level are by kind, not
    unit id, and stay. Departures, and why: the old questions are kept (`Score(item, class)`, `IsUpgrade(item, player,
    equipped)`, `BestFor(base)`), not the sketch's `EquipTarget`, `KeepContext`, `RunewordContext` and `TownContext`
    forms: every caller asks them so today, TownContext is L4 above these L3 services, and the contexts wait for the
    profile (stage 40); `KeepPolicy` is static (pure predicates, no context; a replaceable keep policy, the NIP file,
    comes with its first other implementation); the sale itself (spare potions, scrolls, clutter, the shop's clicks)
    stays TownChores.Sell, only its gear rule moved; synchronous members like the steps round them; the visit's
    `_mercenaryWantsGold` stays the visit's (TownChores), HireMercenary and HireWithSaleGold returning it; the waits are
    the game's clock with their old names, the times its TimeProvider (the system's in the bot), the log lines
    [LoggerMessage] in the same words. Tests: `ItemsTests` (the keep policy, the slots hers and the mercenary's, wearing
    by Strength, the build's weights, the Strength wanted within 40 and not beyond, the sale's rule and charms, the gear
    explained once a game, the stash's policy, fingerprints, planned bases and remembered sockets, Leaf planned with Tir
    and Ral and a refused base left alone only until the next game, the mercenary's kind and the resurrection's price,
    the shops' budget and vendors, the seams); the golden `DecisionGoldenTests` ItemRules and Runewords decisions are
    equal (bot.Selling.IsToSell where bot.Items.IsToSell was). Built and unit-tested only, as this run asked.
    Deferred live check: a `--trail` run of town visits over at least one new game and a Countess run: the "why kept"
    lines ("Carried, not sold: ...", once per item per game, again after a new game) compared with the baseline; a
    runeword made ("Runeword: making ...", "... is in the ...", "Runeword: X is made." and its
    proof screenshot), the runes taken from the stash for it; "Strength wanted: N for a ..." when a clear upgrade needs
    Strength, and the stat points going there; the mercenary resurrected or hired ("Resurrected the mercenary at ...",
    "Hired a mercenary at Greiz ...") and judged in the field ("The mercenary is Act2Defensive (states ...)"), geared
    ("The mercenary wears ... instead of ...", screenshot), an item he refuses not offered again that game but weighed
    again after a new one; the look over the shops once a game ("Looking over the shops with N gold to spend",
    "From X's shop: ...") and the base hunt every 30 minutes ("Runeword bases wanted (weighed in N ms): ...", the towns
    visited, back home); the Countess run choosing its runeword target as before; the stash still storing treasures and
    taking upgrades out (it asks the IStashPolicy now); no new Idle or Slow lines in town against the baseline.

**Phase F: any class**

40. **Profiles and the game scope.** `CharacterProfile` and its records, `ICharacterProfileProvider`,
    `GameScopeFactory`, the scoped `CharacterContext`, and `Profiles.FireSorceress` built from today's tables. The
    roles that read the class become scoped; `ValidateScopes` is on.
    *Working:* `SorceressProfileTests` prove the profile equal to the old tables. *Verify:* a live Act 1 run,
    unchanged.
    Done: `D2Dotnet.Automation.Characters` holds `CharacterProfile` with `CombatStyle` (`CombatKind`), `SkillTable`,
    `BuildPlan` (`StatTarget`, `SkillStep`, `StrengthRamp`, `RespecTrigger`), `MercenaryPlan`, `BeltLayout`, `BuffSpec`
    and `SummonSpec`; `MercenaryKind` moved there from Town (a cross-cutting record may name nothing above L1).
    `Profiles.FireSorceress` is today's build, its tables moved with their comments: SkillTableAttack's AttackSkills,
    CharacterBuild.ByClass[Sorceress] with SorceressStrength (now three `StrengthRamp`s and the cap of 156), RespecQuest's
    Energy rule (`RespecTrigger(Act1DenOfEvil, Energy, 45)`), KindFor's Act 2 Defensive guard, the caster belt (2 healing,
    2 mana), the caster flag, the Fire Ball and Meteor mana a Teleport keeps, RangedPositioning's range 20 and half width
    0.75. `ICharacterProfileProvider` (`CharacterProfileProvider`: the built-in profiles, replaced class by class, and
    `Profiles.Generic(class)` for the rest; `Default` the built-in ones) and the scoped `CharacterContext` (name, class,
    difficulty, seed, profile; set once). `D2Dotnet.Extensions.DependencyInjection` has `AddCharacterProfiles()` (the
    provider, the scoped `CharacterContext` and `CharacterProfile`, `GameScopeFactory`), `AddCharacterProfile(profile)`
    and `GameScopeFactory.Create(seed, player, difficulty)` / `Create(reader)`, returning a disposable `GameScope`. The
    SampleBot registers them and gives the bot the provider and the factory; `Bot.OpenGameScope` opens the game's scope
    after the first entry (Program.cs) and after every new game (`GameScopeOnEntry`, order -100, first of the
    lifecycle handlers), disposing the old one, and logs "Playing <name> as a Fire Sorceress on <difficulty>."
    `Bot.Profile` is the scope's profile. The roles that read the class read the profile: SkillTableAttack takes the
    provider (its table is her class's profile's; a class with none, an empty table, attacks as before),
    `GearEvaluator.FromProfiles` weighs the profile's plan and attack table, CharacterBuild is the runtime of a
    `BuildPlan` (`From(plan)`; `ByClass` built from the built-in profiles for the golden test) and `SpendPoints` spends by
    the game scope's profile. `ValidateScopes` and `ValidateOnBuild` were on since stage 14 and now guard the scoped
    character and profile. Departures, and why: the records hold today's tables in today's shapes (an attack list
    strongest first, stat targets and skill steps with a Strength ramp, a respec by an over-spent stat), not the
    section's kolbot slots and phases, which come with the first profile that needs them (stages 43-50), so no field is
    a table nobody reads; `Survival`, `Immunity` and `GearWeights` are left out for the same reason (and SurvivalOptions is
    L3, which a cross-cutting record may not name); a class without a profile gets `Profiles.Generic(class)`, which gives
    today's answers for that class (no attack table, no plan, KindFor's mercenary, the caster predicate's belt and flag),
    not the section's GenericProfile (melee at range 3, stats to Strength then Vitality), which would change how those
    classes play and comes in its own `behaviour:` commit with the first such class; the roles are not resolved from the
    scope yet: the bot (a process singleton until its parts are resolved from the container) builds them, and they ask
    the provider by her class, which gives the scope's profile, while the scope's `CharacterContext` holds it for the
    build and for what moves next; the other readers of the class (the bind list, the Teleport reserve, the belt, the
    caster predicates, KindFor, the respec gate, HazardService's own fire) stay where they are until stages 41 and 42,
    which have the profile to read now. Tests: `SorceressProfileTests` (the old tables written out and held equal to the
    profile: the attack table, the plan and CharacterBuild.ByClass, the Strength goal at every level and difficulty, the
    respec rule at every Energy, the style; for every class the mercenary, belt, caster flag and reserve, no table and no
    plan without a build, the gear's weights from the profile equal to the old ones; the provider's replacement; the game
    scope's character, one scope per game, the context set once, the profile not resolved outside a scope, a singleton
    capturing it refused); the golden `ClassCombat` and `CharacterBuild` decisions unchanged; SkillTraitsTests read the
    profile's table. Built and unit-tested only, as this run asked.
    Deferred live check: a `--trail` Act 1 run, unchanged against the baseline: the log's "Playing <name> as a Fire
    Sorceress on Normal." at the start and again after each new game (one scope per game, the old one gone); the attack
    choices as before (Fire Ball at packs, Fire Bolt at weak ones, Meteor at a pack standing still, screenshots mid-fight);
    a level-up's stat and skill points spent as before (Strength towards the ramp, the rest Vitality; the skill plan's
    next step); the gear swaps and "Carried, not sold" lines as before; no new Idle or Slow lines.

41. **Class checks out of combat and movement.** `Class == Sorceress` at Bot.cs:2284 and 4060, `OwnFire` and the
    Teleport reserve (2958) move to the profile; the Teleport branches become `IMovement.Can(Blink)` and
    `CanCrossHiddenWalls`; Teleport is bound only when a mobility needs it; `CastTiming` from FCR breakpoints is a
    `behaviour:` commit.
    *Working:* golden tests equal for the Sorceress. *Verify:* a live Sorceress run, unchanged; a test character
    with no Teleport walks the same route.
    Done: `CharacterProfile.OwnGroundFire` holds HazardService's OwnFire (the same four names, matched ignoring case), so
    `GroundFire` leaves out her profile's own fire instead of asking `Class == Sorceress` (the service takes the profile
    provider; `Profiles.Generic(Sorceress)` keeps the names, the other classes have none). `Bot.CanCast`'s Teleport reserve
    is the profile's `MobilityManaReserve`, kept for a skill one of her mobilities casts (Teleport), unless fleeing. The
    Teleport branches ask the movement: `IMovement` gained `Can(kind, MoveContext)` (her as the caller read her, fleeing
    or not), `Has(kind)` (the skill and the mana wherever she stands, in town too; `IMobility.Has`) and `RequiredSkills`;
    `MoveRequest.Only` limits a move to one kind. The curse's hops, Diablo's beam dodge and the approach's hop are
    `Can(Blink)` then `Move` with only a blink (no walk after, as before); the kite's `canHop` and the walk's
    `TeleportTravel` are `Can(Blink, her)`; the moat asks `Has(Blink)` (the quest starts in town, where `Can` says no);
    `HiddenWallStuckHandler` takes the mobilities and crosses with the first usable one that `CanCrossHiddenWalls`.
    `ILegacyFight` lost `TeleportTo`; `Kite` and `CurseEvasion` no longer take the seam. The keys bound are the attack
    skills, the movement's `RequiredSkills` and the tome (`ClassCombat.SkillsToBind(bot)`), the old list for the
    Sorceress. Two `behaviour:` commits: `CastTiming.For(her)` waits her faster cast rate's breakpoint
    (`MainPlayer.CastingFrames` at 40 ms a frame plus the 30 ms the old 550 held over 13 frames: 550 ms at 0% as before,
    470 at 20%, 390 at 63%, 350 at 105%; `FromBreakpoints = false` the old time); and the out-of-mana rule of
    `DefaultSurvivalPolicy` (Bot.cs:4060) asks the context's `UsesMana`, filled from her profile, so every build that
    lives on mana waits for it or leaves, not only a Sorceress. Departures, and why: `OwnGroundFire` is a table on the
    profile, not derived from her skills' missiles in missiles.txt as section 6.3 has it: two of the four (Fire Wall's,
    Blaze's) come from skills not in her attack table, so a derivation from her table would change what she steps out of;
    `SkillTraitsTests` still proves each is made by a Sorceress skill. The gates use `Can(kind, context)` beside section
    5.3's `Can(kind)`, as each read her at its own moment (and fleeing or not); the walk's hops still go through
    `TeleportMobility` and the planner (a second blink would need its own planning, which comes with the Warlock's
    `BladeWarpMobility`). The D2_TELERANGE diagnostic keeps `CanCast(Teleport)`: it measures Teleport itself. The 7 caster
    predicates, the belt, `KindFor` and the respec gate are stage 42's. Tests: `ClassChecksTests` (the fire and reserve
    equal the old ones for every profile), `MovementTests` (with and without Teleport: `Can`, `Has`, `RequiredSkills`, a
    blink-only move doing nothing, a character with no Teleport walking the same route, keys and aim as one without the
    mana; the keys bound), `StuckDoorsWarpsTests` (no wall hopped without a wall-crossing mobility), `CastTimingTests`
    (each Sorceress breakpoint), `DefaultSurvivalPolicyTests` (the mana rule by `UsesMana`); the fight tactics' golden
    fake logs a blink in the old words, so `FightTactics.txt` is unchanged. Built and unit-tested only, as this run asked.
    Deferred live check: a `--trail` Sorceress run through Act 1 and the Durance of Hate, unchanged against the baseline:
    the keys bound as before (Teleport on its key after a new game), "Teleport path to X" and the hops as before, with
    "Teleported N times ...: a cast N s" no slower (at 0% FCR 0.55 s a cast as before; with FCR gear on, the cast's wait
    shorter and no new "No Teleport: cast at ... but she did not move" lines), her own Meteor flames and Fire Wall not
    stepped out of (no "Fire on the ground: meteorfire"), the curse's "teleporting away" and a hidden wall's "Blocked:
    teleported over it" still teleports, Mephisto's moat used (the moat quest's "to Mephisto, for the moat trick"),
    screenshots of a hop, a fight and the moat; no new Idle or Slow lines. Then a character with no Teleport (a new
    Paladin or Barbarian, or the Sorceress before level 18) walks the same route in Act 1: no Teleport bound, no "No
    Teleport" lines, the walk's stuck chain going round a hidden wall, the curse's rule letting the fight go on.

42. **Class checks out of items and town.** The 7 caster predicates become `Profile.UsesMana`; `SpellElement`,
    `ElementSkills` and `ManaPerEnergy` (ItemRules.cs:83-118) come from the profile and `SkillTraits`; belt and
    spares from `Profile.Belt`; `KindFor` from `MercenaryPlan`; the respec gate (Quests.cs:1213-1215) from
    `RespecTrigger`; the overlay's tree names from skilldesc for every class.
    *Working:* the Sorceress values are equal (tests). *Verify:* a live town visit and a gear swap.
    Done: the caster predicates read the profile's `UsesMana`: `GearEvaluator.NeedsOf` (her class's profile through the
    provider it is given, the built-in ones by default), `DefaultSurvivalPolicy` (the context's `UsesMana`, else the
    class's built-in profile: one rule now for the mana before healing and for the out-of-mana wait) and
    `ProfileRestockPlan.UsesMana` (Shop.cs's three copies); `Profiles.Generic` holds the one copy of the class table left,
    for classes without a build. `CharacterProfile` gained `LifePerVitality` and `ManaPerEnergy` (NeedsOf's class tables,
    the Fire Sorceress's 2 and 2), and `BeltLayout` the spares `SpareHealing` and `SpareMana` (6 and 14 for every class, as
    before; the restock plan's, the gold's and the sale's numbers read them). The gear's `SpellElement` is the element
    (`SkillTraits`, skills.txt's EType) most of her build's main attacks share (the maxed attacks, weighed 12; since 14 December 2026 by the damage a level adds, `SkillWorth`), and
    `ElementSkills` the weights of the skill pages those attacks are on: Fire and her fire page (42) for the Fire
    Sorceress, as before. The belt's columns are `ProfileRestockPlan.LayoutOf(profile.Belt, special)`: a boss's antidotes or
    thawing potions take the last column and a mana column stays before it (healing, healing, mana, the special one, for
    every layout of today). `MercenaryService.KindFor(class, difficulty)` is the profile's `MercenaryPlan` on the difficulty
    played (the static class table is gone). The respec gate is `RespecQuest.Wanted(profile, player, completed)`: the
    plan's `RespecTrigger` (the Den of Evil's reward, Energy above 45), the quest asked last; a build without one never
    respecs, as no other class did. The overlay's skill card names each tree from the game's tables for every class
    (`Localization.GetSkillTreeName`: charstats.txt's `StrSkillTab1` to `3` by skilldesc's page, the item line's string
    without its number, "to" and "Skills": "Fire", "Poison and Bone", "Offensive Auras"), sent with each skill line; the
    Sorceress's colours stay. Departures, and why: the tree names come from charstats.txt and the string tables, not
    skilldesc.txt, which holds only the page number (the game's own tab labels are split over several strings,
    "StrSklTree" pieces, while the item line's string is one per tree); a Sorceress with no build of her own (no built-in
    one replaces the Fire Sorceress today) has no spell element instead of Fire, as the element is now her build's;
    `LifePerVitality` and `ManaPerEnergy` keep NeedsOf's numbers (charstats.txt's are other for the Barbarian, 4 life, and
    the Assassin, 1.75 mana), to change in a `behaviour:` commit with the first such build; `HireIn` is not read yet (he is
    hired at Greiz, as before). Tests: `ClassChecksItemsTownTests` (the old code written out: the gear's needs for every
    class, the Fire Sorceress's fire page, a cold build's element and page, a build without a plan; the belt for every
    class and special potion, a mana column kept; the spares; the mercenary on every difficulty; the respec gate at every
    Energy with the quest done or not, the quest asked last; every class's tree names from the installed game); the
    existing `SorceressProfileTests`, `ItemsTests`, `DefaultSurvivalPolicyTests` and `TownServicesTests` against the old
    tables. Built and unit-tested only, as this run asked.
    Deferred live check: a `--trail` town visit of the Sorceress and a gear swap, unchanged against the baseline: the belt
    refilled healing, healing, mana, mana (mana, antidote with Andariel or Radament ahead; thawing with Duriel next),
    spare healing and mana potions bought up to 6 and 14 and the same ones kept at the sale; "The mercenary is
    Act2Defensive" as before (no swap of a geared one); a gear swap with the same "Carried, not sold" scores (her fire
    gear still weighed for Fire); no respec while her Energy is 45 or less (respec-used files untouched); the overlay's
    skill card headed "Fire", "Lightning", "Cold" in their colours (a screenshot of it); no new Idle or Slow lines.

43. **New roles.** `MeleeSwing` (hover held), `MeleePositioning`, `HammerPositioning`, `TrapPlacement`,
    `IBuffStrategy`/`ProfileBuffs`, `ISummonStrategy`/`ProfileSummons`, `IImmunityPolicy`, the Buffs interjection
    and `GenericProfile`. Then one `behaviour:` commit turns on Frozen Armor for the Sorceress.
    *Working:* the Sorceress has no buff until that commit. *Verify:* the contract tests; a live Sorceress run with
    Frozen Armor kept up (screenshots of the state icon).
    Done: `IPositioning` (Combat) with one role per combat kind: `RangedPositioning` answers it from `WayToClearShot`,
    `MeleePositioning` (within `CombatStyle.AttackRange`, new beside the record's positional members with a default of 3,
    the ground between walkable, the spot by the walk round a wall) and `HammerPositioning` (the target 1 to 3.5 away
    with a clear line, every subtile within 2 of her walkable; a corridor spot only when no open one). `MeleeSwing` swings
    a melee build's round (0.9 s, a click every 120 ms) with the target held as the hovered unit and the click not
    standing still so the game walks her into reach; `SkillTableAttack` uses it for a `Melee` profile, the staff stays a
    caster's click. `TrapPlacement` (the spot 3 from the target on the line to her, five traps at most, the table's first
    trap skill) with the `LayTraps` tactic (1650, Trapper only: lays the missing ones, then waits by them, their work
    counted as attacks); the Assassin's trap units join `Monster.IsPet`, so they are never targets. `MoveIntoReach` (1250)
    walks a melee or stationary build to its positioning's spot; `ForCombatKinds` wraps `AvoidRetaliation`,
    `LineOfSight`, `Kite` and `ClearLine` (section 5.3's `AppliesTo`): off for a melee or stationary build.
    `CasterMeleeGiveUp` passes unless `Style.MeleeIsFallback`. `SkillCast` casts once at herself, a unit (held as the
    hovered unit) or a spot through the skill's key. `IBuffStrategy`/`ProfileBuffs` (`BuffMoment` Arrival, BeforeBoss,
    Lapsed: each `BuffSpec` whose state is missing, from its level, out of town, with its mana and key; a cast whose state
    does not show in 600 ms waits 10 s) and `ISummonStrategy`/`ProfileSummons` (each `SummonSpec` while fewer of its
    `Units` stand within 40, no enemy within 15 but before a boss); the `BuffInterjection` (Navigation, priority 150: after
    the fight on the way, before the pick-up) asks both at each step of a walk, `BossFighter` before a boss.
    `IImmunityPolicy`/`ProfileImmunityPolicy` read the profile's new `ImmunityFallback` (a secondary skill, a curse once a
    fight, the mercenary, else skip); `ImmuneTarget` acts on its plan (a cast through `SkillCast`, "left to the
    mercenary", or the old "immune to every attack"). The bind list is the profile's `SkillsToBind()` (attacks, buffs,
    summons) through `SkillTableAttack.SkillsToBind(profile, mobility)`. `Profiles.GenericProfile` is section 6.1's (melee
    at 3, Vitality after the gear's Strength, walking only, Act 2 Might, belt 3/1). The SampleBot wires all of it; the
    golden fight chain mirrors it (`FightTacticsSplit.txt` unchanged). Then `behaviour:` turns on Frozen Armor for the
    Fire Sorceress (`Buffs = [FrozenArmor]`), bound after her attacks.
    Departures, and why: `IPositioning`, `IBuffStrategy` and `ISummonStrategy` are synchronous and take her as read
    (stage 28's and 36's departures), with `Wants` beside `KeepUp`/`Maintain` for the interjection's question at each step;
    the cast at herself is the `SkillCast` class, not a member of `ISkillCaster`, as the aim and hover are still the bot's
    (`ILegacyAttack`). `GenericProfile` is given only to a class value the library has no name for: the eight classes
    keep `Profiles.Generic` (today's answers) until their own profile comes, as giving them a melee profile would change
    how they play without a live proof. The immunity's curse is tried once a fight without reading its strength on an
    immune monster, and a required boss immune to everything stays the boss fight's new game (a tick does not know which
    monsters are required). `TrapPlacement` is a static role with the `LayTraps` tactic, not an `IAttackTactics` hook (one
    hook per attack, the Sorceress's Meteor's). The trap units of Wake of Fire and the sentries come from monstats.txt's
    names as the library has them (`WakeOfDestruction`, `ChargedBoltSentry`, `LightningSentry`, `InfernoSentry`,
    `DeathSentry`), unproven live. Tests: `NewRolesTests` (the generic profile and the provider's fallback; reach, a wall,
    the way round; the spiral, the open, a corridor; the traps' spot, count and skill; buffs and summons due and not; the
    immunity's order and every built-in profile skipping; the gate; a cast by its key, none without, a key that failed;
    the bind list with buffs; the skill's words), `SorceressProfileTests` and `SkillCastingTests` (Frozen Armor bound after
    her attacks). Built and unit-tested only, as this run asked.
    Deferred live check: a `--trail` Sorceress run through Act 1 (a new game, the Blood Moor, the Den of Evil, Blood
    Raven): Frozen Armor bound on a key after a new game, "Frozen Armor put on (on arrival)" on entering an area and "(it
    had worn off)" later, "putting on Frozen Armor" on the panel, the state icon by her life globe in the screenshots,
    "(before the boss)" before Blood Raven; no "did not show on her" lines; fights as before (no new "left to the
    mercenary", no `LayTraps` or `MoveIntoReach` lines, the same tactics in the log), and no new Idle or Slow lines (a
    cast is one key, one click and at most 600 ms for the state).

44. **Paladin.** `Profiles.Hammerdin`; a fresh Paladin from level 1 to Blood Raven, then to the respec at 19.
    *Working:* the Sorceress run is untouched. *Verify:* the Paladin's own trail: melee kills, Holy Shield up, the
    respec, the first hammers.
    Done: `Profiles.Hammerdin` is the Paladin's built-in profile (`Profiles.Builtin`, so the provider gives it to every
    Paladin), marked `Preview` ("Playing <name> as a Hammerdin (a new build, not yet proven in a live run) on Normal.").
    Before the respec she is `Melee` (reach 3, not a fallback) with the table Zeal, Sacrifice, swung through `MeleeSwing`
    (the target held as the hovered unit); a `CombatPhase` from her first point in Blessed Hammer makes her `Stationary`
    with Blessed Hammer first (`HammerPositioning` through `MoveIntoReach`, the ranged tactics off by `ForCombatKinds`,
    the hammers cast in the attack's burst standing still). The provider's `For(player)` gives the phase she plays
    (`CharacterProfile.AsPlayed`, each phase's profile made once), so every role that asks it by her follows the respec;
    `For(class)` stays the first stage. Her `Auras` (Concentration, Holy Fire, Might: the best she has points in) are held
    on the right button: `ProfileBuffs` holds the aura again at each step of a walk once an attack took the button
    (`AuraDue`, `SkillCast.Hold`: a key, no click; "Holy Fire held as her aura (...)" once per change, "holding Holy Fire"
    on the panel), and `MeleeSwing` holds it while she swings with the left button (no Zeal yet, or none affordable).
    Holy Shield is her buff from 24. The plan: Strength as the gear asks, Energy to 25 with the points of 12 and 13
    (`StatTarget.FromLevel`), the rest Vitality; Might 2, Sacrifice 3-5, Holy Fire 6-9, the points of 10 and 11 saved
    (`SkillStep.SavePoints`) for Zeal and Charge at 12 (with Smite, which Charge needs), then Holy Fire. The respec is
    `RespecTrigger(Den of Evil) { AtLevel = 19, OnlyOn = Normal }` (`Holds`; `RespecQuest.Wanted` takes the difficulty),
    and `BuildPlan.AfterRespec` spends the reset's points (`BuildPlan.Current`: once the reset was used on its
    difficulty, or on any later one): Strength 43 then the Sorceress's gear ramps from 43 to a Spirit Monarch's 156,
    the rest Vitality; Blessed Hammer and Concentration 2 (their most at 19), Charge 1, Vigor 2, the rest Blessed Aim
    (6 at 19, 8 at 21), Holy Shield at 24, then the hammers maxed, Vigor, Concentration, Blessed Aim. The gear weighs a
    build by where it goes (`GearEvaluator.FromProfiles`: the plan after the respec, the last phase's attacks; the
    Sorceress has neither). Blessed Hammer is magic (`SkillTableAttack`'s element table) and passes through monsters;
    a magic immune is left to the mercenary (`ImmunityFallback(Mercenary: true)`). Mercenary Act 2 offensive (Might in
    Nightmare) on every difficulty, belt 2/2, `UsesMana`, life 3 and mana 1.5 a point, no Teleport reserve.
    Departures, and why: the attack table keeps today's list shape (strongest first, a skill without points never
    chosen) with the respec's change of style as a `CombatPhase` keyed by a skill's points, not section 6.1's
    `SkillTable.ByLevel` by level (the switch is the respec, whenever it comes); the left skill cannot be set without the
    screen yet (SkillBinder's icon search), so Zeal and the hammers go on the right button and the aura is down while they
    are cast, held again between attacks (section 6.1 has the hammers on the left, Concentration on the right);
    `UsesMana` is true and the belt 2/2, not the sketch's false and 3/1, as a hammer costs 5 mana and more and she lives on
    potions after the respec; the respec is asked from 19 in Normal by the quest runner (the respec quest comes early in
    its list), not "before Act 3's Guardian" (it runs as soon as it is wanted, before any later quest); the reset's skill
    numbers are those level 19 allows (a skill takes at most her level less its own plus one) so its points are spent at
    once, a point the game refuses still waiting as before (no change to the Fire Sorceress's spending); Charge is in the
    plan (Holy Shield and her leveling need it) but is not an `IMobility` (she walks; a charge as a way of moving needs its
    own live proof); `Survival = SurvivalOptions.Melee` is not there (stage 40 left `Survival` out of the profile). The
    tests that held "every class gives the old answers" hold them for the classes still on `Profiles.Generic`, the
    Paladin's old answers read from `Profiles.Generic(Paladin)` (`NewBuilds`). Tests: `HammerdinProfileTests` (the
    profile and its preview mark; the phase by her skills, the provider's, the ranged tactics off in both stages; the
    aura by her points and when it is held again; Holy Shield from 24; the bind list of both stages, the shield and the
    auras; belt, mercenary, immunity; the respec at 19 in Normal only, the Den of Evil asked last, the Sorceress's rule
    unchanged; the plan after the respec; her skill points level by level from 2 to 30 with the game's skill table, the
    reset at 19; her stats; the gear weighed by the hammers), and the old-answer tests above. Built and unit-tested only,
    as this run asked. (The golden `Teleport_decisions` fails since stage 28 moved `NextTeleport` out of the bot, not
    from this stage.)
    Deferred live check: a fresh Paladin with `--trail` from level 1: "Playing <name> as a Hammerdin (a new build, not
    yet proven in a live run) on Normal."; her points as the plan (Might at 2, Sacrifice 3 to 5, Holy Fire from 6, Zeal
    and Charge at 12, Energy at 12 and 13); melee kills in the Blood Moor and the Den of Evil with Zeal swings (the
    target held, she walks into reach; screenshots mid-swing), no "walking into reach" loops or "no place in reach";
    "Holy Fire held as her aura" and the aura's ring round her in the screenshots between fights; Blood Raven killed;
    at 19 in Normal "Respec at Akara" run once (respec-used.txt written), the points spent by the plan after it (Blessed
    Hammer 2, Concentration 2, Blessed Aim 6), the keys bound again (Blessed Hammer, Concentration); then the first
    hammers: she stands with the target on the spiral (`HammerPositioning`), hammers in the screenshots, kills; a magic
    immune "left to the mercenary"; Holy Shield put on from 24 ("Holy Shield put on (on arrival)", its icon by the life
    globe); mana potions drunk before healing while life holds; no new Idle or Slow lines (a held aura is one key press).
    The Sorceress's run unchanged (no aura lines, no "preview").

45. **Necromancer** (`BoneNecro`): Clay Golem, Bone Armor, the Corpse Explosion follow-up. *Verify:* a fresh
    character to Blood Raven and the Countess, with its trail.
    Done: `Profiles.BoneNecro` is the Necromancer's built-in profile (`Profiles.Builtin`), marked `Preview` ("Playing
    <name> as a Bone Necromancer (a new build, not yet proven in a live run) on Normal."). `Ranged` (cast range 20, half
    width 0.75, the wand a fallback) with the table Bone Spear, Teeth (the table takes the strongest with 4 points: Teeth
    until Bone Spear has them); both are magic (`SkillTableAttack`'s element table) and Bone Spear passes through
    monsters. Bone Armor is her buff (once she has its point, at 14), the Clay Golem her summon (`SummonSpec` with
    `MonsterId.ClayGolem`, from 6). The profile's new `CorpseFollowUp` (Corpse Explosion) is cast by
    `CorpseExplosionFollowUp`, an `IAttackTactics` before each attack's aim: of the corpses (`ReadCorpses`, mode 12, within
    her cast range, each tried once an area) the one whose blast (4 subtiles and half a subtile a level: the description's
    2.6 yards and a third of a yard a level) catches the most living enemies, two at least or an elite, cast at as the
    game's hovered unit (`SkillCast.AtUnit`), "Corpse Explosion on a dead Zombie: ... round it" in the log. The
    attack's hook is an `AttackTacticsChain` (the Sorceress's Meteor, then the corpse; each does nothing without its
    skill), and the bot's `PackOpener` is the Meteor's own. A magic immune: `ImmunityFallback.AtCorpse` (new, after the
    secondary skill) asks `CorpseExplosionFollowUp.TakeCorpseNear` for a corpse whose blast catches it, and `ImmuneTarget`
    casts at the corpse the plan names (`ImmunityPlan.Corpse`); then Amplify Damage once a fight, then the mercenary. The
    bind list adds the corpse skill and the immunity's skills (`ImmunityFallback.Skills`; none for the builds before).
    The plan (Maxroll's leveling guide): Strength as the gear asks, Energy to 35 with the points of 2 and 3, Strength to 25
    from 12 and to 47 from 17, the rest Vitality; Teeth from 2 (with the Den of Evil's point), Clay Golem 6, Teeth to 9,
    Amplify Damage 11, Iron Maiden 12, Teeth 13, Bone Armor 14, Bone Wall with Radament's point and 15-16, Corpse
    Explosion 17, Bone Spear 18-20, then Corpse Explosion with Izual's points. The respec is
    `RespecTrigger(Den of Evil) { AtLevel = 26, OnlyOn = Nightmare }` (Nightmare's Akara), and `AfterRespec` spends the 29
    points: Corpse Explosion 10, Bone Spear 9 and Bone Prison 3 (their most at 26; Teeth, Bone Armor, Bone Wall on the
    way), the golem and Amplify Damage 1, the rest Bone Wall, then Bone Spear, Bone Prison, Bone Wall and Teeth maxed;
    Strength as the gear asks, the rest Vitality. Mercenary Act 2 defensive, belt 2/2, `UsesMana`, life and mana 2 a
    point, no Teleport reserve: today's answers for a Necromancer.
    Departures, and why: the table keeps today's list shape with no boss skill of its own (section 6.2's "Bone Spear (+Bone
    Prison)"): Bone Prison and Bone Wall are in the plan but not cast, as a wall round a boss is a placement no role makes
    yet; Iron Maiden is in the plan but not cast (a curse before a boss is no role yet), Amplify Damage only at an immune;
    the follow-up is a hook of `SkillTableAttack` in a chain, not a decorator (stage 36's departure); the blast's radius is
    the description's yards at two thirds of a yard a subtile, unproven live; the reset's numbers are what level 26 allows,
    so its points are spent at once (a point the game refuses later still waits, as before). Tests:
    `BoneNecroProfileTests` (the profile and its preview mark; the table and the ranged tactics; Bone Armor and the golem
    due; the bind list, the Sorceress's and the Hammerdin's unchanged; belt, mercenary and the old answers kept; the
    blast's radius; the corpse picked (two or an elite, the most caught, the nearest, range, used, dying, beside an
    immune); the immunity's corpse, curse and mercenary in order; the chain; the respec at 26 in Nightmare only and the
    plan after it; her skill points level by level from 2 to 30 with the game's skill table and the reset at 26; her stats;
    the gear weighed by Bone Spear); `NewRolesTests` and `SorceressProfileTests` read the new builds' own tests. Built and
    unit-tested only, as this run asked. (The golden `Teleport_decisions` fails since stage 28, not from this stage.)
    Deferred live check: a fresh Necromancer with `--trail` from level 1 to Blood Raven and the Countess: "Playing <name>
    as a Bone Necromancer (a new build, not yet proven in a live run) on Normal."; her points as the plan (Teeth from 2,
    Clay Golem at 6, Energy at 2 and 3, Strength at 12 and 13); Teeth kills in the Blood Moor and the Den of Evil (fights
    from afar, screenshots mid-fight); "Clay Golem cast (1 missing)" after a new game and when he dies, the golem beside her
    in the screenshots and never a target; "Bone Armor put on (on arrival)" from 14 and its icon; from 17 "Corpse Explosion
    on a dead ...: ... round it" and the pack round the corpse dying in the screenshots (if the blast misses, the radius
    is wrong: measure it); a magic immune "hit with Corpse Explosion (a dead ... beside it)" or "cursed with Amplify
    Damage", else "left to the mercenary"; Blood Raven and the Countess killed; mana potions drunk before healing while
    life holds; no new Idle or Slow lines (a corpse's cast is one key and one click). The Sorceress's and the Hammerdin's
    runs unchanged (no corpse lines).

46. **Barbarian** (`WarCryBarb`): Leap as a mobility, the shouts, the Act 1 Fire Rogue. *Verify:* to Blood Raven,
    with its trail.
    Done: `Profiles.WarCryBarb` is the Barbarian's built-in profile (`Profiles.Builtin`), marked `Preview` ("Playing <name>
    as a War Cry Barbarian (a new build, not yet proven in a live run) on Normal."). `Melee` (reach 3, not a fallback) with
    the table War Cry, Bash (the table takes the strongest with 4 points: Bash until the respec), swung through `MeleeSwing`
    with the target held. Bash and War Cry are physical: `SkillTableAttack.Physical` (the damage resistance stops them; apart
    from `Elements`, which `SkillTraitsTests` hold to skills.txt's EType, where a physical skill has none), and War Cry hits
    round her (`AroundHer`, counted with the area skills for a pack); a physical immune is left to the mercenary
    (`ImmunityFallback(Mercenary: true)`). The shouts are `BuffSpec`s kept by `ProfileBuffs`: Battle Command first (a skill
    more for Battle Orders), Battle Orders, Shout, each from her first point. `LeapMobility` (new, `Movement`) is Leap as a
    way of moving: a `Dash` (over monsters, not through a wall: no blink rule takes it, `CanCrossHiddenWalls` false), landing
    as far along a line clear of walls and missile barriers as its points reach (`Reach`: the description's 4.6 yards at a
    point towards 20 with the game's diminishing returns, two thirds of a yard a subtile, less one), cast as Teleport is
    (its key, the cursor on the landing, a right click, a second for her to move); scored above the run when fleeing (an
    escape: the fire and lightning dodges), below the walk otherwise (tried once the walk did not get her there). The bot's
    `Mobilities` are Teleport, Leap and the walk for every class (none can use Leap without the skill; the bind skips a
    skill she lacks). The mercenary: `MercenaryKind.Act1Fire` on every difficulty, `HireIn` the Rogue Encampment;
    `MercenaryService` hires at the plan's town and hirer (`TownNpcs.Of(HireIn).Hireling`: Greiz in Lut Gholein for every
    build before, the same), and a Rogue's kind is read from the arrows that fly within 5 of him (`IsRogueKind`: a fire
    arrow or a cold one; not judged before he shoots), as a Rogue puts no aura on her; a cold one is swapped as Greiz's
    were (Kashya's next entry, up to four, with 10,000 gold, never one who wears gear). `MercenaryScore` keeps a fighter's weighing with no
    build (it borrowed the Barbarian's needs, which have his War Cry skills now; `Runewords_decisions` showed it). The plan
    (Maxroll's Barbarian leveling guide, for one weapon and a shield): Strength as the gear asks, Dexterity to 35 with the
    points of 8 to 10, Strength to 41 from 11, the rest Vitality; Bash 4 by the Den of Evil, the point of 5 saved for Leap at
    6, Bash to 12, Howl and Shout (with Radament's point), Taunt, Battle Cry at 18, Increased Stamina, Battle Orders at 24,
    Increased Speed, Bash to 20 with every point the others cannot take yet, Battle Orders to 5, War Cry at 30, Battle
    Command, then War Cry. The respec is `RespecTrigger(Den of Evil) { AtLevel = 31, OnlyOn = Normal }`; `AfterRespec`
    spends the 34 points: War Cry 2, Battle Orders 8 and Battle Command 2 (their most at 31), Leap, Increased Speed and
    Natural Resistance 1 (with what they need), Bash 1, the rest Battle Cry (13), then War Cry maxed, Battle Cry, Taunt,
    Howl; Strength 43 and Dexterity 60, Dexterity 65 from 34 and 70 from 38, the rest Vitality, Strength then as the
    Hammerdin's ramps. Belt 3/1, `UsesMana` false, life 3 and mana 1.5 a point, no Teleport reserve: today's answers for a
    Barbarian.
    Departures, and why: the guide levels with two weapons (Double Swing at 6, Frenzy at 24, Double Throw) and Mace Mastery
    for scepters; `GearEvaluator` has no off-hand weapon nor a weapon's kind, so the table has no two-weapon skill and those
    points go into Bash (the guide's attack before Double Swing); the guide's saves before Battle Cry and Battle Orders are
    left out (three points stood unspent for levels each, which Bash takes) and Shout comes with Howl, not at 21 (a melee
    build's defense, cheap); the respec is Akara's at 31 in Normal, not after the Cow Level (no role runs it), and leaves out
    the guide's single points in Whirlwind, Concentrate (with Stun), Leap Attack and Mace Mastery, which nothing casts, for
    Battle Cry (a War Cry synergy) and Battle Command's second point; the guide's Dexterity "for 50% block" from 40 has no
    form (no block chance is read), so its numbers are targets; Battle Cry, Howl and Taunt are not cast (a cry before an
    attack is no role yet), only War Cry; `UsesMana` stays false though War Cry costs mana (today's belt and survival for a
    Barbarian; without the mana she bashes or swings); Leap is a `Dash`, not section 5.9's mobility for the moat or the hops
    past packs (it does not cross walls or water), and is not used to travel (one point reaches 7 subtiles: no faster than
    running); the Rogue's kind is read from his arrows (missiles.txt's names and elements), unproven live; the hire has no
    level rule (the guide's Rogue comes at 20). Tests: `WarCryBarbProfileTests` (the profile and its preview mark; melee
    with War Cry then Bash, the ranged tactics off, no two-weapon skill; the shouts due in order, once on him, in town,
    without mana; the bind list with Leap, the Bone Necromancer's unchanged; belt, caster flag and the gear's numbers kept,
    the Act 1 Fire Rogue from Kashya, the others' Greiz; a Rogue's kind by his arrows; the respec at 31 in Normal only and
    the plan after it; his points level by level from 2 to 34 with the game's skill table, none left standing before the
    respec, the reset at 31 spending all 34; his stats; the gear weighed by War Cry, not as a caster), `MovementTests`
    (Leap's reach and landing, its kind, use, score, cast, key and an escape by it); the tests that held the Barbarian as a
    class without a build hold the Druid. Built and unit-tested only, as this run asked. (The golden `Teleport_decisions`
    fails since stage 28, not from this stage.)
    Deferred live check: a fresh Barbarian with `--trail` from level 1 to Blood Raven: "Playing <name> as a War Cry
    Barbarian (a new build, not yet proven in a live run) on Normal."; his points as the plan (Bash from 2, Leap at 6, Dex
    at 8 to 10, Strength at 11); Bash kills in melee in the Blood Moor and the Den of Evil (the target held, he walks into
    reach; screenshots mid-swing), no "walking into reach" loops; a Rogue hired at Kashya ("Hired a mercenary at Kashya
    (the list's entry 1)"), then "The mercenary is Act1Fire (his arrows are of its element)" or, for a cold one, "is not
    Act1Fire" and Kashya's next entry at the next visit (if neither line comes once he shoots, the arrows' names or elements
    are not "firearrow"/"fire": read the missiles near him); a fire or lightning dodge by Leap once he has it (the leap's
    length in the screenshots against `Reach(1)` = 5 subtiles: measure it), no "No Leap: cast towards ... she did not move"
    lines; from 15 "Shout put on (on arrival)" and its icon; Blood Raven killed; healing drunk first; no new Idle or Slow
    lines (a shout is one key and one click, a leap one cast). Later, past the deferred run's reach: Battle Orders from 24
    and Battle Command from 30 put on in that order; War Cry from 30 in packs (stunned packs in the screenshots); at 31 in
    Normal "Respec at Akara" once and War Cry the attack after it. The Sorceress's, the Hammerdin's and the Bone
    Necromancer's runs unchanged (no Leap lines, Greiz as before).

47. **Amazon** (`Javazon`): javelins and bows, the Lower Resist wand rule. *Verify:* to Blood Raven, with its trail.
    Done: `Profiles.Javazon`, the Amazon's built-in build, `[Preview]` (Maxroll's Amazon leveling guide, read
    2026-12-11): ranged at 20 (the Fire Sorceress's style), the base table Poison Javelin, Fire Arrow, Magic Arrow; a
    phase from Exploding Arrow (Exploding Arrow, Fire Arrow, Magic Arrow) and one from Lightning Fury (Lightning Fury).
    Points: Fire Arrow 4, Magic Arrow 1 (the Den of Evil's point), Poison Javelin 5 (6 to 10), Multiple Shot 1, Exploding
    Arrow 20 (12 to 31), then Fire Arrow; stats Dexterity 28 and Strength 27 from 12, Energy 30 from 14, the rest
    Vitality. The respec is `RespecTrigger(Den of Evil) { AtLevel = 38, OnlyOn = Nightmare }`; `AfterRespec` spends the
    42 points: Lightning Fury 9 (its most at 38; Poison Javelin, Lightning Bolt and Plague Javelin on the way), Pierce 5
    (Critical Strike, Penetrate), Dodge, Avoid and Evade 1, the rest Charged Strike (18, 19 at 39; Jab and Power Strike
    on the way), then Lightning Fury, Charged Strike, Lightning Bolt and Power Strike maxed; Strength 50 and Dexterity 110
    at 38 (125 from 44, 140 from 50, 165 from 60), the rest Vitality, Strength then as the Sorceress's ramps. Immunity
    `Curses: [Lower Resist], Mercenary: true`; the Act 2 Might mercenary (today's for an Amazon); belt 2/2 and `UsesMana`
    (every attack of hers costs mana); life 2 and mana 1.5 a point as today. The roles for "javelins and bows":
    `GameDatabase` reads skills.txt's `itypea1-3`/`etypea1-2` (the weapon a skill is cast with: `SkillInfo.Weapons`,
    `ExcludedWeapons`), itemtypes.txt's `Shoots` and misc/weapons' `maxstack`; `Items.WeaponSkills` says whether the worn
    weapon casts a skill (a bow with a quiver that has arrows, javelins with throws left, any weapon for a skill that names
    none; the swap's hands do not count), and `SkillTableAttack` chooses only among the skills her weapon casts (and
    `CanHurt` reads only those); `GearEvaluator.WeaponsWanted` is the weapon type of her first attack with points, and a
    weapon of it is worth `WeaponFitWorth` (40) over one that is not, while one that is not never replaces one that is;
    the swap's items are no longer weighed as worn. The ammunition: the `Ammunition` town step buys a quiver of arrows
    (bolts for a crossbow) at the town's smith while no spare is carried and puts the fullest carried one in her other
    hand when hers is out or under a quarter; `SellPolicy.Keeps` keeps the spare; the javelins' throws count as
    durability (`Bot.LowestDurability` takes `WeaponSkills.ThrowsLeft`), so the smith's repair fills them. The Lower
    Resist wand rule: `Items.SwapCurses` wants the immunity's curses she has no points in from Nightmare and level 30;
    `BaseHunter` (the look over the shops) buys the shop's one-handed weapon with the most charges of it (at least 5),
    the `WearOnSwap` town step puts a carried one on the weapon swap (inventory open, swap key, the weapon slot, swap
    back), and the sale keeps it; `ProfileImmunityPolicy` plans the curse `OnSwap` when she cannot cast it but the swap
    holds it, and `ImmuneTarget` casts it through `Combat.WeaponSwapCast` (the swap key, the skill seen in her list, bound
    if it has no key, cast at the monster as a unit, swapped back in a `finally`; a failure ends the fight as "immune to
    every attack"); `World.CurseMarks` notes the curse on the monster for 15 s, and `MonsterQueries.Resistance` takes
    Lower Resist off (31 at level 1 to 70; a fifth of it off an immune, the game's rule), so her element counts again
    where it now breaks the immunity. `SkillTableAttack`'s elements and area skills gained the Amazon's.
    Departures, and why: the attack table is the list shape by phase, so before Exploding Arrow she throws Poison
    Javelin from javelins or shoots Fire Arrow from a bow, whichever her weapon casts; the weapon wanted follows her first
    attack with points, so a bow replaces the starting javelins from Fire Arrow at 2 and javelins are wanted again at 6
    (found or bought) and from the respec; Charged Strike, a melee strike, is not cast (a profile has one style a phase,
    and hers is ranged): its points are Lightning Fury's synergy, and the guide's boss strike waits for a role that strikes
    in melee inside a ranged build; Multiple Shot and the dodges are in the plan, not cast; the quests' points Exploding
    Arrow cannot take yet (its level cap) wait and go to Fire Arrow at 31, not at once as the guide's Radament and Izual
    (`CharacterBuild` spends in plan order and does not skip a capped step: changing that moves every build's points);
    the respec spends 42 points (the guide's 19 in Charged Strike counts Nightmare's Radament: 18, then 19 at 39); the
    Dexterity "for 50% block" has no form (no block chance is read), so it is a target for a shield of about 40%; the
    mercenary is Greiz's Act 2 Might without the guide's Pike from Halbu (no role buys him a weapon); the curse's effect is
    not read from the monster's states (none are read), so `CurseMarks` holds what she cast; arrows are bought at the
    smith (the research did not settle which vendor sells them: the live check does); `CanHurt` now answers from the
    skills she has points in that her weapon casts, and says yes when there are none (a level-1 character of a new build
    has no points: before, every monster read as immune to her; a `behaviour:` change); the Generic Amazon's belt 3/1 and
    caster flag give way to the build's 2/2 and `UsesMana`.
    Tests: `JavazonProfileTests` (the profile and its preview mark; the base table, the two phases as played, the ranged
    tactics on; the bind list with every phase and Lower Resist; belt, mana, mercenary and immunity; the respec at 38 in
    Nightmare only and the plan after it; the wand wanted from Nightmare and 30, not for her own points, not for a build
    with the curse; the wand with the most charges bought, worn on the swap, held and kept; Lower Resist's numbers and a
    fifth on an immune; a mark for 15 s on one monster; arrows need a bow and a quiver with arrows, javelins their throws,
    a curse no weapon, the swap's hands not hers; the throws left as durability; the ammunition bought (bolts for a
    crossbow) and a fuller quiver put on, the spare kept; the weapon wanted by her first attack with points; her points
    level by level from 2 to 40 with the game's skill table, none left standing at 31, 37 and the reset at 38; her stats),
    `NewRolesTests` (the curse from the swap once a fight, then the mercenary), `TownRoutineTests` and the `TownVisits`
    golden file (the two new steps). Built and unit-tested only, as this run asked. (The golden `Teleport_decisions` fails
    since stage 28, not from this stage.)
    Deferred live check: a fresh Amazon with `--trail` from level 1 to Blood Raven: "Playing <name> as a Javazon (a new
    build, not yet proven in a live run) on Normal."; her points as the plan (Fire Arrow from 2, Magic Arrow at 5, Poison
    Javelin at 6); with her starting javelins Poison Javelin once she has it, and no Fire Arrow cast without a bow (no
    "cast ... nothing left her hand" lines); a bow bought or worn once found ("Wearing ..." with the bow, the javelins
    gone), then "A quiver of arrows for her bow bought from Charsi." and the quiver in her other hand (inventory
    screenshot: if Charsi sells no arrows, read which Act 1 vendor does and fix `Smith()` for ammunition), Fire Arrow shot
    from afar (screenshots mid-fight), the quiver swapped for the spare when low; her javelins' throws refilled at a repair
    (the quantity in the item's tooltip); Blood Raven killed; mana drunk from the 2/2 belt; no new Idle or Slow lines (the
    ammunition step is one trade and one click). Later, past the deferred run's reach: Exploding Arrow from 12 with a bow;
    in Nightmare from 30 "From Akara's shop: a Wand with N charges of Lower Resist, for her weapon swap." and "The Wand ...
    is on her weapon swap." (the swap's screenshot), then at a fire immune "Lower Resist ... from the wand on her weapon
    swap." with the swap and back in the screenshots (W pressed twice, her bow back in hand) and the arrows hurting it;
    at 38 in Nightmare "Respec at Akara" once and Lightning Fury from javelins after it. The other builds' runs unchanged
    (no ammunition or swap lines).

48. **Druid** (`WindDruid`): the Firestorm and Fissure phases. *Verify:* to Blood Raven, with its trail.
    Done: `Profiles.WindDruid`, the Druid's built-in build (`Profiles.Builtin`), `[Preview]` ("Playing <name> as a Wind
    Druid (a new build, not yet proven in a live run) on Normal."; Maxroll's Druid leveling guide, as research.json has it).
    `Ranged` with the staff a fallback, in three phases: the base table Firestorm, Molten Boulder at a cast range of 8; from
    her first point in Fissure (12) Fissure, Firestorm, Molten Boulder at 12; from the respec (Tornado) Tornado at 12.
    `SkillTableAttack`'s tables gained hers from skills.txt and missiles.txt (`SkillTraitsTests` hold them): Firestorm,
    Molten Boulder and Fissure fire, passing over and hitting an area (so in a pack the phase's first area skill is cast,
    for a weak monster the cheapest, Firestorm); Tornado physical (`Physical`) and passing over. Cyclone Armor is her buff
    (`ProfileBuffs`, from her first point, after the respec). Hurricane is the profile's new `FightBuffs`: `FightBuffs`
    (new, `Combat`), an `IAttackTactics` first in the attack's `AttackTacticsChain` (before the Meteor and the corpse; it
    does nothing for a build without one), casts it on herself before an attack when its state is missing ("Hurricane cast
    as the fight is on.", "putting on Hurricane" on the panel), never on the way, and does not wait for its state (a wait
    in a fight is a stand): a cast is not tried again for 2 s. The bind list adds the fight buffs (none for the builds
    before). The plan: Strength as the gear asks, 25 with the points of 12 and 13, 43 from 22, 47 from 26, the rest
    Vitality; Firestorm 5 (with the Den of Evil's point), Molten Boulder 2 at 6 and 7, Firestorm 9 by 11, Fissure a point
    a level from 12 to 15 at 26, Firestorm 14, Fissure 19, Firestorm 20 by 37, Volcano 1. The respec is
    `RespecTrigger(Den of Evil) { AtLevel = 38, OnlyOn = Nightmare }`; `AfterRespec` spends the 42 points: Tornado 15 and
    Hurricane 9 (their most at 38; Arctic Blast, Cyclone Armor and Twister on the way), Cyclone Armor 14, the rest Twister
    (3), then Tornado, Hurricane, Cyclone Armor and Twister maxed; Strength 47, then the Sorceress's ramps from 50, the
    rest Vitality. Immunity `Mercenary: true` (a fire immune before the respec, a physical one after it: the guide's
    "skip"). The Act 2 Might mercenary (today's for a Druid), belt 2/2 and `UsesMana`, life 3 and mana 2 a point as today,
    no Teleport reserve; `OwnGroundFire` is Molten Boulder's `moltenboulderfirepath` (missiles.txt's only stationary fire
    of hers), which she no longer steps out of.
    Departures, and why: the attack table is the list shape by phase (the table takes the strongest with 4 points, or as
    many as the best has), so Molten Boulder (2 points) is cast only when Firestorm is not usable; its physical half is
    not counted (skills.txt's EType is fire), so it is no answer to a fire immune, which is the mercenary's as the guide's
    "skip"; Volcano's point at 38 is in the plan but not cast (the reset comes at once); the quests' points Fissure cannot
    take yet wait and go to Firestorm at 26 (12 there, as the guide's), not at once (`CharacterBuild` does not skip a
    capped step, as for the Javazon); the cast ranges are from missiles.txt, unproven live: Firestorm's waves fly 40 frames
    at 8 against a Fire Ball's 50 at 20 (a third of it, so 8 where the Sorceress casts from 20), Fissure is cast at a spot
    with its cracks round it, Tornado flies 75 frames at 8 (both 12); Hurricane is a fight buff, not one of `ProfileBuffs`
    (it lasts seconds and costs much mana: kept up on the way it would be cast where there is nothing to hurt); the reset's
    42 points leave none unspent (the guide's own numbers leave "5 unspent" that do not add up): the rest goes into Twister,
    a synergy of Tornado and Hurricane and the guide's next skill to max; the optional Grizzly is left out (a summon as a
    decoy is no role yet); no Leaf staff at 19 nor the guide's Pike from Halbu for the mercenary (no role buys a runeword's
    base for a level or a mercenary's weapon). Tests: `WindDruidProfileTests` (the profile and its preview mark; the three
    phases, their cast ranges and the provider's; the ranged tactics on in each; the bind list, no fight buff for the
    builds before; belt, mana, mercenary, immunity and the old gear numbers; her ground fire made by Molten Boulder and her
    skills' traits; Cyclone Armor due after its point, Hurricane not on the way; Hurricane due in a fight and when not;
    cast once, not again for 2 s, again once worn off; the bot's chain with the fight buffs first; the respec at 38 in
    Nightmare only and the plan after it; the gear weighed by Tornado, no weapon wanted; her points level by level from 2
    to 40 with the game's skill table, none left standing at 26, 37 and the reset at 38; her stats); the tests that held
    the Druid as a class without a build (`SorceressProfileTests`, `FightEngineTests`, `TownServicesTests`) hold the
    Assassin. Built and unit-tested only, as this run asked. (The golden `Teleport_decisions` fails since stage 28, not
    from this stage; the architecture tests need the repository's folder, so run them from the tests' own output.)
    Deferred live check: a fresh Druid with `--trail` from level 1 to Blood Raven: "Playing <name> as a Wind Druid (a new
    build, not yet proven in a live run) on Normal."; her points as the plan (Firestorm from 2, 5 by the Den of Evil,
    Molten Boulder at 6 and 7, Strength at 12 and 13); Firestorm kills in the Blood Moor and the Den of Evil cast from
    close (screenshots mid-fight: the waves reaching the target; if they fall short, the cast range of 8 is too long:
    measure it), no "walking into reach" or line-of-sight loops; she does not step out of her own Molten Boulder trail (no
    "Standing in fire" on `moltenboulderfirepath`); mana drunk from the 2/2 belt; Blood Raven killed; no new Idle or Slow
    lines. Later, past the deferred run's reach: Fissure from 12 (the cracks round the target in the screenshots, cast from
    about 12); a fire immune "left to the mercenary"; at 38 in Nightmare "Respec at Akara" once, then Tornado kills,
    "Cyclone Armor put on (on arrival)" and its icon, "Hurricane cast as the fight is on." at the start of fights (the
    storm round her in the screenshots, not cast between fights), no Hurricane recast every attack. The other builds' runs
    unchanged (no Hurricane lines).

49. **Assassin** (`Trapsin`): Burst of Speed, trap placement from level 12. *Verify:* to Blood Raven, with its trail.
    Done: `Profiles.Trapsin`, the Assassin's built-in build (`Profiles.Builtin`), `[Preview]` ("Playing <name> as a Trap
    Assassin (a new build, not yet proven in a live run) on Normal."; Maxroll's Assassin leveling guide, as research.json has
    it). Three phases: the base table Fire Blast, `Ranged` at a cast range of 15 with her claws a fallback; from her first
    point in Wake of Fire (12) `Trapper` with Wake of Fire and Fire Blast, two traps a spot (`CombatStyle.Traps`, new, 5 by
    default: the game's cap); from the respec (Lightning Sentry) `Trapper` with Lightning Sentry and Charged Bolt Sentry,
    five a spot. `LayTraps` lays as many as her style asks (`TrapPlacement.Missing(..., count)`), and with them all laid
    passes to `AttackTarget` when her table holds an attack besides the traps that she can cast (`TrapPlacement.
    HasAttackBesides`: Fire Blast thrown while the Wake of Fire burns), else waits by them as before; a cast that lays none
    passes too (before, an attack was counted for nothing, fight after fight); its log line reads "2 Wake of Fire traps laid
    by it." (was "Lightning Sentrys"). `SkillTableAttack.Choose` leaves traps out (a burst of casts would lay one after
    another past the cap; no build before had a trap in its table), while `CanHurt` still judges by them. Its tables gained
    hers from skills.txt and missiles.txt (`SkillTraitsTests` hold them): Fire Blast fire, flying to where it is aimed and
    bursting there (`PassOver`, `AreaSkills`); Wake of Fire fire; the sentries lightning. `SkillWords` writes "of" and "the"
    small ("Burst of Speed", "Wake of Fire"), as the game does. Burst of Speed is her buff (`ProfileBuffs`, `StateId.
    Quickness`, from her first point at 6). The plan: Energy 35 with the points of 2 and 3, Strength as the gear asks, 25 at
    11, 43 from 22, 48 from 26 (Spirit's Broad Sword), the rest Vitality; Fire Blast 4 (2 to 4 with the Den of Evil's point),
    Claw Mastery 1, Burst of Speed 2, Fire Blast 5, Burst of Speed 5, Wake of Fire a point a level from 12 to 20 at 31, then
    Fire Blast. The respec is `RespecTrigger(Den of Evil) { AtLevel = 38, OnlyOn = Nightmare }`; `AfterRespec` spends the 42
    points: Lightning Sentry 15 and Death Sentry 9 (their most at 38; Fire Blast, Shock Web and Charged Bolt Sentry on the
    way), Burst of Speed 3 (Claw Mastery), Cloak of Shadows and Mind Blast 1 (Psychic Hammer), the rest Charged Bolt Sentry
    (9), then Lightning Sentry, Charged Bolt Sentry, Shock Web and Fire Blast maxed; Strength 48, then the Sorceress's ramps
    from 50, the rest Vitality. Immunity: a Death Sentry by a corpse beside a monster her element does not hurt
    (`ImmunityFallback.AtCorpse`, from its points after the respec), Lower Resist from the wand on her weapon swap (stage
    47's `SwapCurses`, from Nightmare and 30), else the mercenary. The Act 2 Might mercenary (today's for an Assassin), belt
    2/2 and `UsesMana`, life 2 and mana 1.5 a point as today, no Teleport reserve, no ground fire of her own.
    Departures, and why: the guide's Fire Blast "for bosses" and Wake of Fire "for crowds" have no form (one table a phase,
    no boss skill), so from 12 two traps are laid at every fight, a boss's too, and Fire Blast is thrown while they burn;
    the quests' points Wake of Fire cannot take yet wait and go to Fire Blast at 31 (8 there), not at once (`CharacterBuild`
    does not skip a capped step, as for the Javazon and the Wind Druid); Cloak of Shadows and Mind Blast are in the plan, not
    cast (crowd control is no role yet); the Death Sentries "once corpses exist" are cast only at an immune monster, by a
    corpse beside it, not in every fight (the cap of five is shared: one laid among the Lightning Sentries takes the place of
    one); the respec's Charged Bolt Sentry is 9, not the guide's 10 (which counts Nightmare's Radament: 10 at 39); the cast
    range of 15 for Fire Blast and the traps is unproven live; no Leaf staff at 19 nor the guide's Pike from Halbu (no role
    buys a runeword's base for a level or a mercenary's weapon); `ManaPerEnergy` stays NeedsOf's 1.5 (charstats.txt's 1.75
    would move her gear's scores; the War Cry Barbarian kept his 3 life too). Tests: `TrapsinProfileTests` (the profile and
    its preview mark; the three phases, their kinds, trap counts and cast ranges, the provider's; the ranged tactics on in
    each; every other build at five traps; two traps or five at a spot, never past the cap; Fire Blast thrown beside the
    traps, a wait by the sentries; the bind list with Death Sentry and Lower Resist; belt, mana, mercenary, immunity and the
    old gear numbers; the wand wanted from Nightmare and 30; her skills' elements and traits, no ground fire of hers; Burst of
    Speed due from its point, out of town, not while up; the respec at 38 in Nightmare only and the plan after it; the gear
    weighed as a caster's, no weapon wanted; her points level by level from 2 to 40 with the game's skill table, the quests'
    points waiting to 31 and none left at 31, 37 and the reset at 38; her stats), `FightEngineTests` (a trap never chosen
    for a burst, Fire Blast thrown beside it, the sentries judging what she hurts), `NewRolesTests` (the skill's words); the
    tests that held the Assassin as a class without a build (`SorceressProfileTests`, `FightEngineTests`,
    `TownServicesTests`) hold the Warlock. Built and unit-tested only, as this run asked.
    Deferred live check: a fresh Assassin with `--trail` from level 1 to Blood Raven: "Playing <name> as a Trap Assassin (a
    new build, not yet proven in a live run) on Normal."; her points as the plan (Fire Blast from 2, Claw Mastery at 5,
    Burst of Speed at 6 and 7, Energy 35 by level 3); Fire Blast kills in the Blood Moor and the Den of Evil thrown from
    afar (screenshots mid-fight: the bombs bursting on the target; if they fall short or fly past, measure the cast range
    of 15), no "walking into reach" or line-of-sight loops; "Burst of Speed put on (on arrival)" from 6 and "putting on Burst
    of Speed" on the panel, its icon by her life globe in the screenshots, "(it had worn off)" later, no "did not show on
    her" lines (if it shows, the state is not `Quickness`: read her states); mana drunk from the 2/2 belt; Blood Raven
    killed; no new Idle or Slow lines. Later, past the deferred run's reach: from 12 "2 Wake of Fire traps laid by it." and
    "laying Wake of Fire traps by the ..." on the panel, the traps (monstats' `WakeOfDestruction`; if none is counted, read
    the trap units' class) by the target in the screenshots and Fire Blast thrown while they burn (no "waiting by her ...
    traps" while she has Fire Blast's mana), no trap laid in a burst; a fire immune "left to the mercenary" before
    Nightmare 30; in Nightmare from 30 the Lower Resist wand bought and worn on the swap, as the Javazon's; at 38 in
    Nightmare "Respec at Akara" once, then "5 Lightning Sentry traps laid by it." and "waiting by her Lightning Sentry
    traps while they hit the ..." (the sentries at one spot in the screenshots, her traps never targeted), a lightning immune
    given a Death Sentry by a corpse beside it. The other builds' runs unchanged (no trap lines; skill names on the panel
    only changed in their small words).

50. **Warlock** (`AbyssWarlock`): Miasma Bolt, the demons as summons, `BladeWarpMobility` from 18. *Verify:* to
    Blood Raven, with its trail, and a Blade Warp hop in the screenshots by level 18.
    Done: `Profiles.AbyssWarlock`, the Warlock's built-in build (`Profiles.Builtin`: every one of the eight classes has one
    now), `[Preview]` ("Playing <name> as an Abyss Warlock (a new build, not yet proven in a live run) on Normal."; the log
    line's article follows the name; Maxroll's Abyss Warlock leveling guide, as research.json has it, every skill checked
    against the installed game's skills.txt). Three phases, all `Ranged` at a cast range of 20 with her dagger a fallback:
    Miasma Bolt; from her first point in Miasma Chains (12) the chains with Miasma Bolt behind; from her first in Abyss (30)
    Abyss, the chains and the bolt. `SkillTableAttack` gained the three (magic; the chains and Abyss `PassOver`; all three
    `AreaSkills`; `SkillTraitsTests` hold them) and a table of cooldowns (skills.txt's localdelay: Abyss 30 frames, 1.2 s, no
    other build's attack has one): a skill with a cooldown is cast once, not in a burst, and left out of the choice until it
    is over. The plan: Dexterity 25 at 6, Strength 25 at 7 and 8, 48 from 19 (Lam Esen's five with it), the rest Vitality;
    Miasma Bolt 11 (2 to 11 with the Den of Evil's point), Miasma Chains 4, Sigil: Lethargy (Radament's), Levitate, Echoing
    Strike and Blade Warp at 16, 17 and 18, Miasma Chains 11 (Izual's two), Enhanced Entropy at 24, Miasma Chains 17 then 20,
    Abyss from 30. The respec is `RespecTrigger(Den of Evil) { AtLevel = 40, OnlyOn = Nightmare }`; `AfterRespec` spends the
    47 points: Miasma Bolt 3, Miasma Chains 20, Enhanced Entropy 2, Abyss 10, Levitate, Echoing Strike, Blade Warp, Summon
    Goatman, Demonic Mastery, Summon Tainted, Summon Defiler, Blood Oath, Consume and the three sigils 1, then Abyss, Miasma
    Bolt, Sigil: Death 8 and Enhanced Entropy 8 as the guide to 75, then both maxed; Strength 48 and Dexterity 35, the rest
    Vitality. The demons: one `SummonSpec(SummonDefiler) { OrElse = [SummonTainted, SummonGoatman] }` (new: the skills cast
    instead when she has no points in the first, their units counted together), as skills.txt's three share pettype "demon"
    with petmax 1 until Demonic Mastery's fifth point; `ProfileSummons.Due` gives the best she has as its spec. Immunity: a
    magic immune left to the mercenary (the guide's "skip"). The Act 2 Might mercenary, belt 2/2, `UsesMana`, life 2 and mana
    1.5 a point (today's for a Warlock), `MobilityManaReserve` Miasma Chains and Miasma Bolt (kept after a Blade Warp).
    `BladeWarpMobility`: TeleportMobility's cast and hop telemetry moved verbatim into a base, `CastBlinkMobility` (the
    skill, its name and verbs in the lines, a cooldown, the wait for a cast that has not moved her are a blink's own;
    Teleport's lines and times unchanged), shared by Blade Warp: a `Blink` from her point at 18, with a melee weapon in her
    hand (`WeaponSkills.CanCast`: skills.txt's requiresweapon, itypea1 mele), 15 mana, its 0.8 s cooldown (localdelay 20)
    waited out before a cast and a hop, 1.3 s (travelling) or 2 s waited for her to move (the blade flies first), score 1.9
    (below Teleport's 2, above the walk and a leap), `CanCrossHiddenWalls` false. The bot's `Mobilities` are Teleport, Blade
    Warp, Leap and the walk; the `Walker` takes the blinks (Teleport, Blade Warp) and hops with the first she can use, along
    the teleport path for one that crosses walls, along its own walking path for one that does not, the trip's line in the
    blink's words ("Warped N times on the way to ..."); the moat (`Act3TheGuardian`) asks for a blink that crosses walls.
    Departures, and why: the guide's Miasma Bolt "for bosses" has no form (one table a phase, no boss skill), so the
    strongest with the points is cast at every monster, Abyss once it has 4 (the table's rule); "after all Nightmare
    quests" has no form (the trigger has no quest of its own), so the respec is asked at 40 in Nightmare, where the guide's
    Nightmare ends; one demon is kept, not section 5.9's three (the game keeps one); the guide's Consume of the Defiler
    before a boss, the sigils (Lethargy for control, Death under Baal's pack, Rancor) and Bind Demon are points in the plan,
    not cast (no role consumes a summon, casts a sigil at a spot or binds a monster yet), so section 5.9's "Sigils" for the
    immunity is the mercenary; Echoing Strike and Levitate are points on the way to Blade Warp, not cast; whether the blade
    crosses a hidden wall or water is unproven, so Blade Warp counts as crossing none (the hidden walls and the moat are
    Teleport's, and her walk hops along its path); the cast ranges are a Fire Ball's 20 (Miasma Bolt flies 50 frames at 20
    as a Fire Ball does), Blade Warp's hop the teleport's 18 (its blade flies 20 frames at 36, about three quarters of a Fire
    Ball's flight), all unproven live; no Staff of Teleportation from Ormus at 20 to 23 (no role buys a weapon for a skill);
    no Strength ramp to a Monarch's after the respec (her off-hand is a grimoire); life and mana a point stay NeedsOf's (the
    guides' 3 and 2 would move her gear's scores, as the Assassin kept hers). Tests: `AbyssWarlockProfileTests` (the profile
    and its preview mark, every class with a build; the three phases, their cast ranges and the provider's; the ranged
    tactics in each; Abyss's cooldown the only one; the bind list with the demons and Blade Warp; belt, mana, mercenary,
    immunity, the reserve and the old numbers; her skills magic, their traits, Blade Warp's row (hers, 18, a melee weapon);
    one demon kept, the best she has, none while one stands near, before a boss, not in town; a summon without `OrElse` as
    before; the respec at 40 in Nightmare only and the plan after it; the gear weighed as a caster's; her points level by
    level from 2 to 41 with the game's skill table and the reset at 40; her stats), `FightEngineTests` (Abyss cast once, the
    chains while it cools down, Abyss again after 1.2 s, a magic immune not hurt), `MovementTests` (Blade Warp a blink below
    Teleport crossing no wall; its mana, weapon and town; the cooldown waited out before a cast and a hop; "Warped" in the
    trip's line; its longer waits; a movement with Blade Warp and no Teleport blinks with it); the tests that held the
    Warlock as a class without a build hold a class the library has no name for. Built and unit-tested only, as this run
    asked. (The golden `Teleport_decisions` fails since stage 28, not from this stage; the architecture tests need the
    repository's folder, so run them from the tests' own output.)
    Deferred live check: a fresh Warlock with `--trail` from level 1 to Blood Raven, and on to 18: "Playing <name> as an
    Abyss Warlock (a new build, not yet proven in a live run) on Normal."; her points as the plan (Miasma Bolt from 2, 3 by
    the Den of Evil; Dexterity at 6, Strength at 7 and 8) (if she starts with a point in Miasma Bolt, the plan's 11 comes a
    level early and the point of 11 waits for the chains: check the panel's skills at 2); Miasma Bolt kills in the Blood
    Moor and the Den of Evil thrown from afar (screenshots mid-fight: the bolt and its cloud on the target), no "walking into
    reach" or line-of-sight loops; mana drunk from the 2/2 belt; Blood Raven killed; no new Idle or Slow lines. By 18: Blade
    Warp bound to a key, then hops on the way: "Warped N times on the way to ..." with a cast's time and the gap between
    hops, a Blade Warp hop in the screenshots (the blade, then her at its landing), no "No Blade Warp: cast at ... but she
    did not move" lines (if they come: the hop of 18 is past the blade's reach, or the walking path's hop lands behind a
    wall: measure the reach), no wait over 200 ms but the cooldown's rest between hops; with a bow or no melee weapon in her
    hand no Blade Warp is tried. Later, past the deferred run's reach: Miasma Chains from 12 (the bolts leaping between
    monsters in the screenshots); Abyss from 33 or so cast once then the chains ("Abyss" never twice within 1.2 s in the
    log); a magic immune "left to the mercenary"; at 40 in Nightmare "Respec at Akara" once, then "Summon Defiler cast (1
    missing)" once a demon is down and never two demons fighting for the place (no Summon Defiler line every few seconds);
    a hidden wall or the moat never tried with Blade Warp. The other builds' runs unchanged (Teleport's lines word for word,
    the Sorceress's hops as before, no Blade Warp lines).

    A profile drops `[Preview]` only after its live run. A class whose run fails stays preview and is fixed at the
    root before the next class starts.

**Phase G: activities and goals**

51. **GoalRunner.** `IActivity` with an adapter over the old `IQuest`; `GoalRunner` with the `IInterruptHandler`
    chain cut from QuestRunner.Run's catch ladder in order; `PriorityActivitySelector` reproducing Next/NextAlive;
    reason strings to the reporter; `NoSwallowedInterruptsTests` switched to enforcing.
    *Working:* `QuestRunner.Run` forwards to `GoalRunner`. *Verify:* a golden test over recorded quest-state
    sequences gives the same order; live: a NeedTown retry, a LowLife retreat, a Stuck new game.
    Done: `Activities.IActivity` (Title, a `LogName` for the log's lines that named a quest by its id, IsDone, `Readiness`
    Ready/NotYet/Blocked with a reason, MinimumLevel, RewardGivers, Run) and `ActivityContext` (the reporter, for now);
    `Goals.IGoal`, `IActivitySelector` and `ActivityChoice` (the activity and its reason), `PriorityActivitySelector`
    (QuestRunner.Next moved verbatim: the first not done and ready, asked twice over as before, the reason "the next quest
    not done: <title>"), `IRequiredLevelPolicy` (RequiredLevel, Record with `TryOutcome.DrivenOut`), `IInterruptHandler`
    with `InterruptResolution` (Resume, Reselect, NewGame, Stop, and a death met while handling) and `InterruptContext`
    (the activity, the context, the run's `GoalRunState`: the stucks in a row), and `GoalRunner`: QuestRunner.Run's loop and
    NextAlive moved verbatim (the try count and its 300 cap, the try line, the chores' re-pick, the level wanted and the
    levelling within its reason, the run within the choice's reason through `IActivityReporter.Because`, the 30 deaths,
    the death loop's own catches). The catch ladder is cut into handlers in its order (`GoalRunner.DefaultHandlers`):
    `DangerInterruptHandler` (LowLife or TooDangerous: counted, out of the game), `NeedTownInterruptHandler` (to town and
    the same quest again; "Life" or "Mana" counted; stuck on the way logged; hurt on the way out of the game),
    `DiedInterruptHandler` (counted, then the runner's death loop), `StuckInterruptHandler` (the walk's blocks cleared, a
    new game on the third in a row), `StoppedInterruptHandler` (the stop goes on); an error that is no interrupt goes to
    `UnexpectedErrorHandler` (its stack and a screenshot, out of the game, the fifth in ten minutes goes on), through the
    runner's `catch (Exception) when (e is not AutomationInterruptedException)`, which takes what the old
    `when (e is not BotStopped)` took. `TooDangerousException` is now an `AutomationInterruptedException` (section 7.2's
    family; QuestRunner.Run caught it beside LowLife); no catch changes with it. The seam `Migration.ILegacyGoalRunner`
    (ReadLevel, Level, Trying, Prepare, LevelUp, Starting, Completed, ExitAndRetry, Retreat, Respawn, ClearWalkBlocks,
    Screenshot) is implemented by the SampleBot's `QuestRunner`, with the loop body round each try moved there verbatim
    (calibration, the hurt check, the start out of town, the first quest log and timings, the healer, points, skills,
    rewards, books and the town visit), and so is `IRequiredLevelPolicy` (the guide's boss level, the beatings and the hard
    tries, CountBossBeating) until stage 52. `LegacyQuestActivity` adapts each old `IQuest` (one adapter a quest, always
    ready) and `LegacyQuestGoal` lists them; `QuestRunner.Run` forwards to `GoalRunner.Run` a difficulty at a time and
    keeps the difficulty's end (the rewards, Tyrael's portal, the next difficulty); `QuestRunner.Next` forwards to the
    selector. `NoSwallowedInterruptsTests` enforces: no catch of every exception lets an interrupt be taken (the 16 found
    carry `when (e is not AutomationInterruptedException)` now: each read the game's memory or ran on a thread of its own
    where no interrupt is thrown, so nothing changes; the overlay's, the probes', the hang probe's, the input hook's install,
    and `Bot.Describe`'s `when (e is not BotStopped)`), the library's interrupt names are read beside the SampleBot's
    aliases, and only the goal layer (`D2Dotnet.Automation.Goals`) catches an interrupt by name. Departures, and why:
    synchronous (`Run`, `Handle`), like every step round them; Run returns nothing (the runner asks IsDone after it, as
    before, so a check that throws does so where it did); the selector does not put levelling or gold farming first yet
    (the runner asks for the level after the town chores, as QuestRunner.Run did, and gold farming is the first quest of
    the list: stage 52's `EscalatingLevelPolicy`, `LevellingActivity` and `IFundsRequests`); every resolution but Stop goes
    back to the selector, which picks the same quest while it is the first not done (the old loop's way); the death loop
    stays the runner's (the handlers hand it the death). The 14 catches of an interrupt by name outside the goal layer that
    stage 51 found (the levelling's TooDangerous, the walk's and the cube's Stuck recoveries in the library, Program.cs's
    stop and exit codes, the Cairn Stones', the red portal's, a probe's) are listed in the test, which fails on a new one
    and on a listed one gone, so the list only shrinks as their code moves (stages 52 to 69); moving them now would change
    what they do. Tests: `GoalRunnerTests` (the selector: the first not done with its reason, twice over, the not ready and
    blocked passed over; the run in order within each reason; an errand to town and the same activity again, a flight for
    life counted, hurt on the way out of the game; low life and too dangerous out of the game; a death counted and come
    back from, on the way out too, the 30 deaths; stuck three times in a row a new game, a try through starts the count
    again; a stop goes on; the unexpected error out of the game and the fifth in ten minutes goes on, ten minutes apart
    never; 300 tries; the chores' re-pick without their round again; the levelling first within its reason; dead when the
    next is looked for brought back first; TooDangerous an interrupt), `DecisionGoldenTests.GoalRunner_picks_in_QuestRunner_order`
    (the selector over the quests as activities picks what the old Next picked at each recorded town moment and over the
    quest-state sequence, the Countess runs due and waiting; `QuestRunner_next`'s golden file unchanged through the
    forwarder), `NoSwallowedInterruptsTests` enforcing. Built and unit-tested only, as this run asked.
    Deferred live check: a `--trail` run that shows the same lines as before stage 51, word for word: "<quest>: try N at
    level L.", "Started out of town ...", the first quest log, timings, stats, skills and missing waypoints once, the reasons
    on the panel ("the next quest not done: <quest>", "level L is below the W wanted for <quest>: levelling first"); a
    NeedTown retry (an errand: "Retreat"/town portal lines, then the same quest's "try 2" and the quest going on, the
    screenshots in town and back); a LowLife or TooDangerous exit ("... Leaving the game to try again.", a new game, the
    same quest again, and for an act boss "beaten by the boss N times"); a Stuck new game ("... Stuck three times in a
    row. Leaving the game to try again.") or at least "... Trying <QuestId> again."; a death brought back ("Died in ...",
    "Pressing Esc", the corpse picked up) and the quest again; End stops the run with its exit code as before; no new Idle
    or Slow lines, and no "Unexpected error" lines that were not there before.

52. **Levelling, funds, farming.** `EscalatingLevelPolicy`, `GuideLevellingPlan` (LevellingGuide.cs),
    `LevellingAreaSelector` + `AreaDifficultyMemory`, `IFundsRequests` replacing the double `IsDone`, `GoldFarmRun`
    and `BossRun` (Countess).
    *Working:* the selector order test of stage 51 still passes. *Verify:* live: a levelling stretch chosen with its
    reason on the panel; a gold-farm trigger.
    Done: `Activities.GuideLevellingPlan` (`ILevellingPlan`: LevellingGuide.cs moved verbatim, its boss levels and places;
    `LevellingGuide` forwards), `AreaDifficultyMemory` (QuestRunner's `_tooHardToLevel` over `IAreaDifficultyStore`, the
    same too-hard-to-level.txt, and `_drivenOutOnce`: the first flight at a level noted, the second makes the area too hard,
    kept), `LevellingAreaSelector` (`ILevellingAreaSelector.Choose` and `EasierThan`: GuideAreas, BestLevellingAreas,
    PalaceOpen and EasierElsewhere moved verbatim; `QuestRunner.GuideAreas` forwards for Program.cs), `LevellingActivity`
    (LevelUp and LevelUpUntil moved verbatim with the areas explored this game; `ILevellingProgress` gives the policy its
    `Levelling` flag and `LevellingIn`), `Goals.EscalatingLevelPolicy` (QuestRunner's RequiredLevel, HardTryLevel,
    CountHardTry and CountBossBeating moved verbatim with their state: the guide's boss level raised every second beating,
    a level more every third hard try, the 60 s debounce, the 2% boss-progress rule, gold farming's flights not counted,
    the levelling's flights to the area memory; time from a `TimeProvider`), `Activities.IQuestActivity` (the quest an
    activity belongs to, which the policy keys its counts by as it did by `IQuest.Id`, and `WaitsForGuideLevel`: false for
    the boat and the Hell Gate, as before), `Farming.IFundsRequests` with `FundsRequests` and `FundsRequest` (GoldFarmQuest's
    `_requested`, `_target` and `_farming`; `Request` logs "Gold farming first: ..." as before) and `IFundsActivity`,
    `Farming.GoldFarmRun` (GoldFarmQuest moved verbatim; `GoldFarmOptions` holds its 1,000, 5,000 and level 11 and the spots),
    `Farming.BossRun` with `BossRunPreset`, `BossRuns.CountessForRunewordRunes`, `BossRunOptions` (3 in a row, 20 minutes,
    a gain of 30, level 12) and `BossRunState` (CountessRunesQuest moved verbatim). `PriorityActivitySelector` takes the
    funds requests: one ask, then the gold farming first if a request opened on the way and it is due, which is what the
    second ask found (it is the first of the list); without them it asks twice over as before. The SampleBot's
    `GoldFarmQuest` and `CountessRunesQuest` stay in `QuestRunner.Quests` as forwarders (their place, id and title are the
    list's: the golden `QuestRunner_next` is unchanged), `GoldFarmQuest.Funds` is the run's one blackboard (the statics
    were), `LegacyQuestActivity` is an `IQuestActivity` and the gold farming's a `LegacyFundsActivity` (`IFundsActivity`),
    built by `QuestRunner.Activities`. Seams: `Migration.ILegacyLevelling` (the act, the town, her and the monsters, her
    waypoints, the acts reached, the quest list's checks as GuideAreas asked them, the avoided areas, the travel, Tristram
    through the stones, the exploration, the retreat, the portal forgotten, a new game, the points), implemented by
    `QuestRunner`; `Migration.ILegacyFarming` (the difficulty, the town, her, her gold, the monsters, the acts reached, the
    items owned, the Countess target, the travel, the exploration, the pick-up, the boss fight, the full town visit, a new
    game, and `FarmingMode`: no potions, chests within 30 and pick-ups within 25, as GoldFarmQuest set and put back),
    implemented by `Bot` (Bot.Farming.cs). Departures, and why: `IFundsRequests` lives in `Farming` (L4), not `Goals`, since
    `GoldFarmRun` reads and writes it and a layer uses only those below it; the farming flag is the blackboard's beside the
    request (Request's guard reads it, as it read `_farming`), not GoldFarmRun's, which is made anew round the bot each time
    (as BossRun is round its `BossRunState`): the quests are one static list made before any bot; the policy's counts are
    its own for the run, not yet in a `CharacterMemory` store (they were QuestRunner's fields, kept for the run); the goal
    runner still levels through `ILegacyGoalRunner.LevelUp` after the town chores (Prepare), now `LevellingActivity.LevelUp`,
    since putting the levelling first in the selector would run it before the chores, a behaviour change for its own commit
    once the town routine moves; the `TooDangerous` catch of the levelling moved with it into the library (listed in
    `NoSwallowedInterruptsTests` under LevellingActivity.cs). Tests: `LevellingFundsFarmingTests` (the guide; the area
    memory; the level wanted: the guide's level for an act boss and not for the boat, the beatings every second a level
    more, one fight one beating within a minute, the 2% progress, the hard tries every third a level more and on the way to
    the boss, gold farming's flights not counted, the levelling's to the memory, nothing in town; the levelling: the best
    fresh area and points, a new game when all are explored, too dangerous out by portal and on, easier areas elsewhere,
    Tristram through the stones and avoided areas last; Act 1 Normal's areas; the easier waypoint areas over the game's
    data; the funds requests; a request made by a later check puts gold farming first with the funds as the second ask
    did; the gold farming's start, end and a purchase's price, its round over the Pit; the Countess three in a row then
    twenty minutes and her target every five minutes), `DecisionGoldenTests.GoalRunner_picks_in_QuestRunner_order` (the
    selector with the funds over the activities as QuestRunner builds them still picks what the old Next picked; the
    Countess runs reset through their `BossRunState`), `QuestRunner_next` unchanged. Built and unit-tested only, as this
    run asked.
    Deferred live check: a `--trail` run where she levels before a boss: "level L is below the W wanted for <quest>:
    levelling first" on the panel, "Level L: levelling to W in <areas>." in the log, the areas explored (screenshots in
    them), points spent, a new game when they are all explored, and the boss quest tried once the level is reached; a flight
    while levelling ("Driven out (in X) while levelling in Y, the first time at level L.", then "...: an easier area until
    level L+1." and the next area); an act boss's beatings ("<quest>: beaten by the boss N times; levelling to L first.");
    a gold-farm trigger (below 1,000 gold, or the mercenary's resurrection: "Gold farming first: a mercenary (to 12,000).",
    "Gold: G: farming gold until T.", "Gold farming in <spot> ...", no potions bought, the town visit, a new game, then
    "Gold: G: done farming." and the quest list going on); Countess runs when a runeword wants her runes ("Countess runes
    for ... run 1 of 3", her fight, three new games, "3 runs done; on with the game"); too-hard-to-level.txt still read and
    written; no new Idle or Slow lines.

53. **Quest shapes.** `QuestActivity` (template method), `QuestSteps` (Travel, Locate, ClearAround, Interact,
    PickUp, FetchFrom, VisitAllPresets, Transmute, KillBoss, TakeObjectPortal, DeliverTo) and `WieldScope`.
    *Working:* only tests use them yet. *Verify:* unit tests against `FakeGameState`.
    Done: `Quests.QuestActivity` (an `IQuestActivity`; `Run` is the template: the quest's `QuestItems` kept, then its
    `RunQuest(QuestContext)`; the old `IQuest`'s defaults: level 1, ready, no reward givers, waits for the guide's level,
    done once the quest log says the goal is met as ClearAreaQuest asked it; `Title` from `QuestTitles`, the quest log's
    names, `LogName` the id as the log's lines had it), `QuestServices` (the seam, the clock, the equipment, the logger) and
    `QuestContext` (the quest, the goal runner's context, `Steps`, `Bot`, `Status`, `Log`); `Quests.QuestSteps`, a chain
    run in order by `Run`: `Travel`, `TravelToTown`, `Locate` (the first of the classes the level places), `ClearAround`
    (an object) and `ClearAroundLocated`, `Interact` (an object) and `InteractWithLocated`, `PickUp`, `FetchFrom`
    (FetchQuestItem, KhalimPartQuest and Act3.FetchFrom merged, with `FetchOptions`: the classes the level may place it
    as, the reach, the fight round it, and `FightWhatItCalls`, the Gidbinn altar's minute of fighting what it calls),
    `VisitAllPresets` (Terror's End's seals: nearest first, each fought round and clicked until open, then the quest's own
    step at each; `VisitOptions`), `Transmute` (to town, the cube, the output checked; also from a `CubeRecipe`),
    `KillBoss` (ClearAreaQuest's boss: to where the level places it, the level explored until it is in sight, the fight;
    `required` fails when it lives), `TakeObjectPortal` (Act2.ToCanyon's portals, the waypoint on arrival), `DeliverTo` (to
    the NPC's own town and a talk), `Wield`/`PutBackWeapon`, `Do`, `Say`, `Proof`, and `FailingWith` (a failure is a
    `NavigationStuckException`, the old `Stuck`, unless the quest stops otherwise, as Act 1's `BotStopped` did);
    `Items.EquipmentService` with `WieldScope` (`Wield` wears a quest weapon and returns the scope, whose `Dispose` wears
    the replaced weapon again once; `PutBack` for a town chore after an interrupt) over `Persistence.IWieldStore`
    (`WieldFileStore`: old-weapon-<character>.txt with the unit id, so a restart mid-quest still puts it back;
    `InMemoryWieldStore`). Seams: `Migration.ILegacyQuestSteps` (her, the items, objects, monsters and quest log read, the
    travel, the presets, the walk and the traveller's go-to, the exploration, the fights, the object clicks, the pick-up and
    the quest items kept, the talk, the wait for an area, the waypoint here, the cube, the trail's screenshot) and
    `Migration.ILegacyEquipment` (her name, Act3.WearInHand, which now returns the weapon taken off, and
    Act3.WearOldWeapon, which now takes the weapon to wear, the static as before when none is given), implemented by `Bot`
    (Bot.Quests.cs). Departures, and why: synchronous (`RunQuest`, `QuestSteps.Run`), as `IActivity` is since stage 51; the
    overloads with a located object are named `ClearAroundLocated` and `InteractWithLocated` (the public API analyzer
    forbids two overloads with optional parameters); one wording for the lines the three fetch copies each worded their own
    way ("<quest>: got the <item>."), and the "At the <shown> (the map places a <placed>)." line only when
    the two differ; `QuestSteps` puts a wielded weapon back only when its steps went through (no `finally`: an interrupt
    leaves the quest weapon worn and the old weapon's id on disk for `PutBack`, as the Compelling Orb quest left it for the
    town chore, and no catch by name outside the goal layer is added); `EquipmentService` lives in `Items` beside the
    equipment's future clicks, which still are the SampleBot's. Tests: `QuestShapesTests` (22, over a `FakeGameState` the
    fake bot reads and answers each step in: the chain deferred and in order; FetchFrom after ClearAround and alone, the
    class the level places and the one the game shows, its failures and `FailingWith`, the altar's called fought until
    the item is carried, three quiet rounds, the minute; Interact and its failure; the seals nearest first, opened, the
    step at each, none placed; Transmute and its check; KillBoss placed, explored, required; the object portal, already
    there, not taken; DeliverTo the NPC's own town; Wield put back at the end, kept on an interrupt, the restart's weapon
    from disk; the file store; QuestActivity's template and defaults; every quest named). Built and unit-tested only, as
    this run asked.
    Deferred live check: none of its own (only tests use the shapes until stage 54); with stage 54's quests on it: a
    `--trail` run where a FetchFrom quest (Tools of the Trade's Malus) walks up, fights round, clicks once and picks the
    item up ("<quest>: got the <item>." in the log, the "at the" and "got the" screenshots), and, from stage 56,
    Khalim's Will worn at the Compelling Orb and the old weapon worn again after it (old-weapon-<character>.txt written
    then deleted); no new Idle or Slow lines.

54. **Act 1.** Den of Evil, Sisters' Burial Grounds, Search for Cain, Forgotten Tower, Tools of the Trade, Sisters to
    the Slaughter, Travel East, Respec, Rewards and Waypoints into `Quests.Act1`, on L3 verbs.
    *Working:* the catalogue mixes moved and adapted quests. *Verify:* a live Act 1 with a quest-done screenshot for
    each.
    Done: `Quests.ClearAreaQuest` (the SampleBot's ClearAreaQuest moved verbatim: to the area, the boss or the named super
    unique where the level places it, the level explored until it is in sight, the fight, back to the giver for the quest
    log) and Act 1's classes of its shape, `Quests.Act1.DenOfEvil`, `SistersBurialGrounds`, `ForgottenTower` and
    `SistersToTheSlaughter` (the list's arguments); `Quests.Act1.SearchForCain` (moved verbatim: the stones first without
    scroll or key, the tree, a new game when it gives nothing, Akara, the stones in rounds, the portal, Cain's cage; the
    stones' file through `IQuestProgressStore`; `EnterTristram` for the levelling); `Quests.Act1.ToolsOfTheTrade` on the
    quest shapes (`Travel`, `FetchFrom` the Malus, `DeliverTo` Charsi, its stop a stop through `FailingWith`);
    `Quests.TravelEast` (TravelEastQuest moved verbatim, for every act's way on: the guide's menu, Tyrael's portal, the
    cinematics); `Activities.RespecActivity` (RespecQuest moved verbatim, `Wanted` with it; Enter is `VirtualKeys.Return`),
    `Activities.RewardsActivity` (RewardsQuest moved verbatim: which rewards wait, the act's town, the talk, which anvil;
    `Imbuable`; the items judged by the `IItemEvaluator`, the library's GearEvaluator) and
    `Activities.CollectWaypointsActivity` (WaypointsQuest moved verbatim); `Quests.Act1.Act1Quests.All`, the act's own part of
    the list in its order. Seam: `Migration.ILegacyActQuests` (the game's data, the difficulty, the profile, the menus, the
    level's NPC presets in the world, a walk without a fight, an object clicked by its unit, a new game, the acts she has
    been in, the cinematics, the NPC menu's options, a key, the dialog's close, the failure's screenshot, the quest log's
    picture, the waypoints and their activation, and the anvil's clicks), implemented by `Bot` (Bot.Quests.cs, each member
    the call the old quests made, to the L3 services the bot holds: `Session.NewGame`, `Cinematics`, `Shops.ChooseOption`,
    the `WaypointRegistry` and `WaypointTraveler`), with `Bot.QuestServices` (the bot, the clock, an `EquipmentService` over
    the `WieldFileStore`, the logger). The SampleBot's `ClearAreaQuest`, `SearchForCainQuest`, `ToolsOfTheTradeQuest`,
    `TravelEastQuest`, `RespecQuest`, `RewardsQuest` and `WaypointsQuest` stay in `QuestRunner.Quests` as forwarders that make
    the library's quest anew round the bot (as the stage 52 forwarders do), keeping what the quests kept between runs (the
    rewards and waypoints given up, as sets the activities take): the catalogue mixes moved quests and adapted ones (Acts 2
    to 5), and the golden `QuestRunner_next` and the selector's order are unchanged. Departures, and why: on the L3 verbs
    through a seam, not the services themselves, since those are built round the bot until the GameAgent of stage 59 (the
    seam names the verbs; the bot forwards to the services); Respec, Rewards and Waypoints are in `Activities` (section 3's
    `RespecActivity`, `RewardsActivity`, `CollectWaypointsActivity`), not `Quests.Act1`, since the rewards and waypoints are
    every act's and the respec an errand, not a quest; `ClearAreaQuest` and `TravelEast` are in `Quests`, shapes every act
    uses (the later acts reach them through the forwarders until their stages); the anvil's clicks (the worn item taken off,
    the panel's drop and button) stay the SampleBot's behind `ILegacyActQuests.Anvil` until the equipment's clicks move;
    Tools of the Trade's fetch is `FetchFrom`'s (a fight within 15 after the click and the pick-up within 15, the bot's
    default reach, as every fetch; its lines "<quest>: the HoradricMalus from the Malus in Barracks." and "<quest>: got the
    HoradricMalus."; the "at the Malus" screenshot as before) and Charsi `DeliverTo`'s (her own town, the Rogue
    Encampment, where `bot.Town` was the act she stood in); the Cairn Stones' catch of a stop moved with the quest into the
    library (listed in `NoSwallowedInterruptsTests` under Quests/Act1/SearchForCain.cs). Tests: `Act1QuestsTests` (25, over
    the quest shapes' fake, now `QuestFakes.cs`, with the act quests' seam: the Den explored and Akara, met on the way
    without a talk; Blood Raven where placed, fought, Kashya; a quest log that does not move on; the Countess where the map
    places her, a super unique no preset places, an unknown name; the Search for Cain with the scroll, without scroll or
    key (the stones, the tree, a new game, Akara, the stones), the tree failing twice, the stones opened before, in
    Tristram; Tools of the Trade fetched and delivered, carried, never dropped; Travel East by the menu, by Tyrael's portal,
    stuck, done once in the next act; the respec reset with Enter and marked, failed, not wanted; the rewards talked for and
    the imbue on the anvil, a failure not tried again, `Imbuable`; the waypoints in order, one failing; `Act1Quests.All`'s
    order), `DecisionGoldenTests.QuestRunner_next` and `GoalRunner_picks_in_QuestRunner_order` unchanged. Built and
    unit-tested only, as this run asked.
    Deferred live check: a `--trail` run of Act 1 on a fresh character with a quest-done screenshot for each: "Act1DenOfEvil:
    to DenOfEvil.", the den explored, "back to Akara", "Proof Act1DenOfEvil goal met"; Blood Raven ("BloodRaven is placed
    at ...: going there.", her fight, Kashya); the Search for Cain (the tree's scroll, Akara, the Cairn Stones' rounds, the
    portal, "Entering the portal to Tristram.", Cain's cage; cairn-stones-<character>.txt written); the Countess ("TheCountess
    is placed at ..."); Tools of the Trade through FetchFrom ("Act1ToolsOfTheTrade: the HoradricMalus from the Malus in
    Barracks.", the "at the Malus" and "got the HoradricMalus" screenshots, Charsi); Andariel and Akara; the respec when the
    build asks for it (respec-used.txt, the points spent again); the rewards (Kashya's, Charsi's imbue on the anvil, the quest
    log pictured); the act's waypoints; Warriv east through the cinematic to Lut Gholein; the panel naming each quest as
    before; no new Idle or Slow lines.

55. **Act 2.** Radament, the Horadric Staff (FetchFrom), Tainted Sun, Arcane Sanctuary, the Summoner, the Seven
    Tombs (PlaceStaff, EnterLair). *Verify:* a live Act 2.
    Done: `Quests.FetchQuest` (the SampleBot's FetchQuestItem on the quest shapes: `Travel`, then `FetchFrom`, which does its
    steps in its order with its reaches; each fetch says when it is done) and Act 2's `Quests.Act2.FetchHoradricCube` (the
    Halls of the Dead 3's chest, until carried), `FetchStaffOfKings` (the Maggot Lair 3's chest) and `TaintedSun` (the Claw
    Viper Temple 2's altar; both until carried or the staff made or used), with `StaffProgress` (Act2.HasStaff,
    StaffPlaced, StaffDone verbatim); `Quests.Act2.RadamentsLair` (the ClearAreaQuest shape with the list's arguments);
    `Quests.Act2.HoradricStaff` (`QuestSteps.Transmute` with `CubeRecipes.HoradricStaff`, see below); `Quests.Act2.TheSummoner`
    and `ArcaneSanctuary.ToCanyon` (SummonerQuest and Act2.ToCanyon moved verbatim; the sanctuary's portal is
    `QuestSteps.TakeObjectPortal`, as stage 53 lifted it from here; the journal, the Summoner's fight and the journal's red
    portal as they were); `Quests.Act2.SevenTombs` (SevenTombsQuest moved verbatim with `PlaceStaff`, `EnterLair` and
    `TrueTomb`); `Quests.Act2.Act2Quests.All`, the act's part of the list in its order (Radament, the cube, the shaft, the
    amulet, the staff, the Summoner, the tombs, the rewards, the waypoints, Meshif east). Seam: `Migration.ILegacyActQuests`
    gains the act she is in (`CurrentAct`, the old bot.Act.Act), the levels of its map (`LevelPlaces`, the old
    bot.Act.Find(tomb)'s object presets), a fight with one monster by its unit (`Fight`: the Summoner, Duriel), her town
    portal opened here and taken back (`OpenPortalHere`, `ReturnThroughPortal`), the inventory opened, the panels closed,
    the cursor cleared, and the orifice's `ImbuePanel` (`ImbuePanelOpen`, `ImbuePickUp`, `ImbueDrop`, `ImbueAccept`: the
    panel the bot holds, its clicks those of stage 22), implemented by `Bot` (Bot.Quests.cs). The SampleBot's
    `FetchQuestItem` (now by the item it fetches), `TransmuteStaffQuest`, `SummonerQuest`, `SevenTombsQuest` and `Act2`
    (HasStaff, StaffPlaced, StaffDone, TrueTomb for Program.cs) stay as forwarders that make the library's quest anew round
    the bot, so the golden `QuestRunner_next` (each entry's type, id, title and level) and the selector's order are
    unchanged; Radament's `ClearAreaQuest` forwarder makes `RadamentsLair`. Departures, and why: the plan's "Horadric Staff
    (FetchFrom)" is the three fetches on `FetchFrom`; the staff's transmute is a `behaviour:` commit of its own: the old
    quest put the shaft and the amulet into the cube by hand at fixed cells and took the staff out of the first column,
    and it now goes through the cube service of stage 38 (`Town.HoradricCube`, as Khalim's Will and the rejuvenations do:
    the same trip to town and the same room made for the staff, and besides what was left in the cube taken out first,
    the inputs packed by size, the staff taken from where the game put it), its lines and screenshot the `Transmute`
    step's ("Act2TheHoradricStaff: StaffOfKings, AmuletOfTheViper into the cube.", "The cube made a HoradricStaff (at x,y
    in it).", "HoradricStaff is made.", the "HoradricStaff" screenshot) instead of "The Horadric Staff: the shaft and the
    amulet into the cube." and "The Horadric Staff is made."; a fetch's first line is written on arrival in the level, not
    before the travel, as Tools of the Trade's since stage 54, and its failures are FetchFrom's ("<area> has no
    <container>.", "No <item> after the <container>."); the sanctuary portal's failure reads "Could not take the
    ArcaneSanctuaryPortal to ArcaneSanctuary." (TakeObjectPortal's); the journal's red portal is not `TakeObjectPortal`
    (it is opened by the journal and waited for, never placed); the two library fetches of the staff's quest are titled
    for the panel by what they fetch ("The Horadric Cube", "The Staff of Kings"; the forwarders keep the list's titles);
    the orifice's panel goes through the seam's members rather than the `ImbuePanel` itself, as the panel reads its
    widget from the game and a quest test could not open it; `ArcaneSanctuary`, `StaffProgress` and `TrueTomb` are public
    statics, since the SampleBot's forwarders (and Program.cs's tomb) call them. Tests: `Act2QuestsTests` (18, over the act
    quests' fake, now in `QuestFakes.cs` with the wearable evaluator, out of `Act1QuestsTests`, with what Act 2 borrows:
    Radament where placed and Atma; the Horadric Cube fetched; a fetch with no container or nothing dropped; the staff's
    pieces wanted until carried, the staff made or placed; the staff transmuted in town and a transmute that makes none;
    the Summoner by the journal, its red portal and the canyon's waypoint, already in the sanctuary, no journal, a portal
    that does not take her; the true tomb; the Seven Tombs with the staff placed, the way down, Duriel, Tyrael and Jerhyn;
    through the sanctuary first without the canyon's waypoint, the Summoner left; the staff placed before; back through
    her portal to Duriel; from another act and no tomb; the orifice's panel shut, the lair's portal never shown; when the
    Seven Tombs are done; `Act2Quests.All`'s order), `Act1QuestsTests`, `DecisionGoldenTests.QuestRunner_next` and
    `GoalRunner_picks_in_QuestRunner_order` unchanged, `LayeringTests` and `NoSwallowedInterruptsTests` green. Built and
    unit-tested only, as this run asked.
    Deferred live check: a `--trail` run of Act 2 with a quest-done screenshot for each: Radament ("Radament is placed at
    ...: going there.", his fight, Atma, the Book of Skill read); the three fetches through FetchFrom
    ("Act2TheHoradricStaff: the HoradricCube from the HoradricCubeChest in HallsOfTheDeadLevel3.", the same for the
    StaffOfKings in MaggotLairLevel3 and the AmuletOfTheViper in ClawViperTempleLevel2, the "at the" and "got the"
    screenshots); the Horadric Staff through the cube service (the behaviour change: "StaffOfKings, AmuletOfTheViper into
    the cube.", "The cube made a HoradricStaff", the staff in the inventory, the "HoradricStaff" screenshot, nothing left
    in the cube); the Summoner (the sanctuary's portal from the palace cellars, its waypoint, "To Horazon's Journal at
    ...", "The Summoner found.", the journal's red portal, the canyon's waypoint, "in the Canyon of the Magi"); the Seven
    Tombs ("the true tomb is TalRashasTombN", the staff dropped on the orifice and its button, "The Horadric Staff is in
    the orifice.", the way down, her portal opened by Duriel, "Duriel found", "Duriel dead", Tyrael, Jerhyn, the quest log
    after Duriel), a flight from Duriel and back through her portal if one happens; the act's rewards and waypoints;
    Meshif east to the Kurast Docks; the panel naming each quest as before; no new Idle or Slow lines.

56. **Act 3.** Golden Bird, Blackened Temple, Khalim's Will (FetchFrom merges KhalimPartQuest and Act3.FetchFrom),
    Lam Esen, Gidbinn, Mephisto with `MephistoMoatTactic` and `CouncilTactic` beside it, Hell Gate.
    *Verify:* a live Act 3, the moat trick in the screenshots.
    *Done:* `Quests.Act3`, moved verbatim onto `QuestActivity` (the bot's calls the seams', `Bot.Log` the quest's logger,
    `Stuck` a `NavigationStuckException`, `BotStopped` an `AutomationStoppedException`, the waits the services' clock with
    their old names): `KhalimPartQuest` is the `FetchQuest` shape as `KhalimsPart` (`FetchKhalimsEye`, `FetchKhalimsBrain`,
    `FetchKhalimsHeart`; `FetchQuest` now takes `FetchOptions`, the three Khalim chests the classes the level may place);
    `KhalimsFlail`, `TransmuteKhalimsWill`, `CompellingOrb` (the will worn by `QuestSteps.Wield` and put back by
    `PutBackWeapon`, the `EquipmentService` of stage 53 that calls the SampleBot's `Act3.WearInHand`/`WearOldWeapon`, the
    old weapon kept on disk too; a throw leaves the will worn for the town's `WearOldWeapon` chore, as before);
    `BlackenedTemple`; `Act3.FightCouncil` as `CouncilTactic.FightUntil`; `MephistoQuest` as `TheGuardian` with the moat
    trick as `MephistoMoatTactic` (`CanUse`: a blink that crosses the water and that she has, stage 41 and 50's rule;
    `FightAtTheMoat` returns `MoatOutcome.NotLured` or `Fought`, the quest then falling back to the plain fight, the
    `ClearAreaQuest` shape with the old arguments); `HellGate`; `LamEsensTome`, `BladeOfTheOldReligion` and `GoldenBird`
    (`Act3.FetchFrom` is `QuestSteps.FetchFrom` within 6 with `FightWhatItCalls`); `Act3.WillMade`/`OrbSmashed` as
    `KhalimsWillProgress`; `Act3Quests.All` (given the movement and mobilities for the moat). Seam `ILegacyActQuests`
    gains `TopUpMana` and `RightClickInInventory` (the Potion of Life), implemented by `Bot`. The SampleBot's Act 3 quests
    stay as forwarders (types, ids, titles and reward givers unchanged, so `QuestRunner_next` and the selector's order
    are); `Act3` keeps `GoalMet`, `WillMade`/`OrbSmashed` (forwarders) and the weapon swaps of `ILegacyEquipment`;
    `FightCouncil`, `FetchFrom` and `WearWill` went with their callers. Departures, and why: neither tactic is registered
    in the `BossFighter`'s chain: the quests hold them and ask them, as the old code called them, because the chain is
    asked by `KillBoss` after the walk up to the boss (fought on the way, Mephisto is not lured; nothing fights the
    council through that walk) and the Guardian's plain fallback would ask the moat again; each still implements
    `IBossTactic` (priority 20; the council's `CanUse` in Travincal and its `Fight` until the boss the context tells is
    down; the moat's `Fight` true when lured and dead). The Khalim parts' lines are `FetchFrom`'s ("Act3KhalimsWill: the
    KhalimsEye from the KhalimChest2 in SpiderCavern." on arrival, "Act3KhalimsWill: got the KhalimsEye."), a level with
    no chest failing with "SpiderCavern has no KhalimChest1."; the altars' fetches add an "at the <container>" screenshot,
    write "At the <shown> (the map places a <placed>)." only when the two differ, and "<quest>: got the <item>." for
    "Got <item>."; the library classes' panel titles name what they fetch or do ("Khalim's Eye", "Khalim's Flail",
    "Khalim's Will", "The Compelling Orb"; the forwarders keep the list's). Khalim's Will's transmute stays verbatim (its
    own lines, no failure when no will comes out) rather than `QuestSteps.Transmute` as the Horadric Staff's became at
    stage 55: the same cube service either way, and no behaviour change was needed. Tests: `Act3QuestsTests` (27, over
    the act quests' fake, which gains `TopUpMana`, the right click and `StandAt`); `LayeringTests` and
    `NoSwallowedInterruptsTests` green. Built and unit-tested only, as this run asked.
    Deferred live check: a `--trail` run of Act 3 with a quest-done screenshot for each: the three Khalim parts through
    FetchFrom ("Act3KhalimsWill: the KhalimsEye from the KhalimChestN in SpiderCavern.", the "at the" and "got the"
    screenshots, the same for the brain in FlayerDungeonLevel3 and the heart in SewersLevel2Act3); the Gidbinn (Ormus first
    when not started, the altar or its decoy, the Flayers it calls fought, "got the TheGidbinn", Ormus and Asheara, the
    quest log); Lam Esen's Tome (the temple named, the tome fetched, Alkor, the quest log); the Golden Bird (the hunt,
    Meshif, Alkor, "Drank the Potion of Life." with her life up); the flail from the council ("The High Council near: a
    town portal left standing for the fight.", the portal in a screenshot, "got Khalim's Flail"); the Blackened Temple
    (Cain when the log has not moved on); Khalim's Will transmuted; the Compelling Orb with the will in hand ("Wearing
    KhalimsWill", the orb clicked, "The Compelling Orb is smashed.", "Wearing her <weapon> again"); Mephisto by the moat
    trick (the mana topped up short of him, the round of teleports, "A town portal standing at the moat.", "Mephisto lured
    to the moat", the "Mephisto at the moat" and "Mephisto killed" screenshots, Cain), and once with a character without
    Teleport the plain fight; the Hell Gate to the Pandemonium Fortress; the act's rewards and waypoints; the panel naming
    each quest as before; no new Idle or Slow lines.

57. **Act 4.** Fallen Angel, Hell Forge, Terror's End with `DiabloSealsTactic`. *Verify:* a live Act 4.
    *Done:* `Quests.Act4`, moved verbatim onto `QuestActivity` (the bot's calls the seams', `Boss.Fight` the
    `ILegacyQuestSteps.FightBoss`, the walk with its fight on the way the seam's `WalkTo`, `Bot.Log` the quest's logger, `Stuck` a
    `NavigationStuckException`, `Clock.Sleep` and `DateTime.UtcNow` the services' clock with their old names):
    `TheFallenAngel` (Izual, the `ClearAreaQuest` shape with the list's arguments, as Act 1's and Radament's);
    `HellsForge` (HellForgeQuest verbatim: the soulstone from Cain when not carried, the Hellforge in the River of Flame,
    Hephasto in up to four rounds, the stone set, the hammer worn by `QuestSteps.Wield` for up to four strikes and put back
    by `PutBackWeapon`, the `EquipmentService` of stage 53 calling the SampleBot's `Act3.WearInHand`/`WearOldWeapon`, the
    old weapon kept on disk too; as before the hammer is put back after the strikes whatever they did, and the check that
    throws comes after); `TerrorsEnd` holding `DiabloSealsTactic` (an `IBossTactic`, priority 20, `CanUse` in the Chaos
    Sanctuary, `Fight` the seals opened nearest first through `QuestSteps.VisitAllPresets` (stage 53's lift of this very
    loop; its chain named "Terror's End" so the lines read as before), at each the second's pause and `FightSealBosses`
    verbatim, then Diablo waited for at the star with the mana topped up, the seal bosses hunted round the seals up to
    twice, and fought; true when killed); `Act4Quests.All` (the Fallen Angel, Hell's Forge, Terror's End, the act's
    rewards and waypoints, Tyrael's way to Harrogath). No seam member was needed. The SampleBot's `HellForgeQuest` and
    `TerrorsEndQuest` stay as forwarders, and its `ClearAreaQuest` forwarder makes `TheFallenAngel` for Izual (types,
    ids, titles and reward givers unchanged, so `QuestRunner_next` and the selector's order are). Departures, and why:
    the tactic is held and asked by its quest, not registered in the `BossFighter`'s chain, as the Act 3 tactics of
    stage 56 (the chain is asked by `KillBoss` after the walk to the boss, and Diablo is placed nowhere until the seals
    are open); the Chaos Sanctuary with no seal is checked before the visit so it still fails with "The Chaos Sanctuary
    places no seals." (VisitAllPresets words it its own way); the tactic's kill line and picture are named by the
    context ("Diablo killed.", as before for Diablo). Tests: `Act4QuestsTests` (12, over the act quests' fake, nothing
    added to it: Izual where placed and Tyrael; Hell's Forge with the soulstone from Cain, the hammer from Hephasto and
    the strike with it in hand, her weapon worn again; the soulstone carried; Cain giving none and no forge; no hammer
    after four rounds; a forge not taking the strike, the weapon worn again before the throw; the seals nearest first
    with their bosses and Diablo at the star; De Seis hunted round the seals and Diablo waited for again; Diablo not
    coming after two hunts; no seals; the tactic's `CanUse`, priority and boss; `Act4Quests.All`'s order);
    `Act3QuestsTests`, `LayeringTests` and `NoSwallowedInterruptsTests` green. Built and unit-tested only, as this run
    asked. (`DecisionGoldenTests.Teleport_decisions` fails before and after this stage: it calls the bot's
    `NextTeleport` by reflection, which an earlier stage moved; not this stage's.)
    Deferred live check: a `--trail` run of Act 4 with a quest-done screenshot for each: Izual ("Act4TheFallenAngel: to
    PlainsOfDespair for Izual.", "Izual is placed at ...: going there.", his fight, Tyrael, the two skill points); Hell's
    Forge ("Hell's Forge: Mephisto's Soulstone from Cain." when not carried, Cain, "Hell's Forge: to the Hellforge in the
    River of Flame.", Hephasto fought, the "got the Hellforge Hammer" screenshot, the stone set, "Wearing HellforgeHammer",
    the strike, "Wearing her <weapon> again instead of HellforgeHammer", the "the soulstone smashed" screenshot with the
    gems picked up, old-weapon-<character>.txt written then deleted, Cain's reward); Terror's End ("Terror's End: to
    DiabloSealN." nearest first, "DiabloSealN is open.", "Seal boss ... fighting it." for the Grand Vizier, Lord De Seis
    and the Infector, the "the seals open" screenshot, the mana topped up, Diablo at the star, the "Diablo killed"
    screenshot, "Terror's End: the goal is met."; a De Seis hunt if one happens); the act's rewards and waypoints;
    Tyrael's way to Harrogath; the panel naming each quest as before; no new Idle or Slow lines.

58. **Act 5 and the end.** Siege on Harrogath, Rescue on Mount Arreat, Prison of Ice, Betrayal of Harrogath, Rite of
    Passage with `AncientsTactic`, Eve of Destruction with `BaalWavesTactic`, and `NextDifficulty` (TheEnd.Enter).
    *Verify:* a live Act 5 and the entry into Nightmare.
    *Done:* `Quests.Act5`, moved verbatim onto `QuestActivity` (the bot's calls the seams', `Boss.Fight` the
    `ILegacyQuestSteps.FightBoss`, the walk with its fight on the way the seam's `WalkTo`, `bot.TravelTo(town, fight: true)`
    its `TravelTo`, `Bot.Log` the quest's logger, `Stuck` a `NavigationStuckException`, `BotStopped` the
    `AutomationStoppedException`, `Clock.Sleep` and `DateTime.UtcNow` the services' clock with their old names):
    `SiegeOnHarrogath` (Shenk, "Siege Boss", the `ClearAreaQuest` shape with the list's arguments, as Izual);
    `RescueOnMountArreat` (the cages the highlands place, nearest first, each gone to, its guards fought and opened by
    its unit, then Qual-Kehk and the quest log's picture); `PrisonOfIce` (Anya seen, Malah's potion, Anya thawed, the
    scroll; done only once the scroll is read, as before); `BetrayalOfHarrogath` (Anya's red portal, Nihlathak, Anya);
    `RiteOfPassage` holding `AncientsTactic` (an `IBossTactic`, priority 20, `CanUse` on Arreat Summit, `Fight` the altar
    walked to and touched when the Ancients are not awake, the 20 s wake, then the rounds of the nearest Ancient until the
    quest log says the goal is met or 20 s pass with none to fight; true when it is); `EveOfDestruction` holding
    `BaalWavesTactic` (an `IBossTactic`, priority 20, `CanUse` in the Throne of Destruction or the Worldstone Chamber,
    `Fight` the waves fought from beside the throne until his portal is open, every branch of the old loop as it was, the
    portal taken, then Baal found and fought; the old static `_wavesBegunAt` the tactic's own state, as section 7's
    table has it); `TheEnd` (Enter verbatim); `NextDifficulty` (an `IActivity`: the difficulty's end of
    `QuestRunner.Run`, Hell the last, else `TheEnd.Enter` then a game on the next difficulty from the character
    selection or by a new game, the stop when none starts, the "<difficulty> begun" picture; `Advance` says whether it
    went on; `Readiness` Ready only once every quest it is given is done, section 9's rule; `Title` "On to Nightmare",
    as a player says it); `Act5Quests.All` (the Siege, the Rescue, the Prison, the Betrayal, the Rite, the act's rewards
    and waypoints, the Eve). The seam `ILegacyActQuests` gained a level's placements of an object (the cages), a fight
    that passes some monsters over (Baal on his throne), the enemies about a spot, the nearest open ground, the inputs sent
    so far, the game's and the character selection's reads, the end cinematic skipped, and a game started from the
    character selection or anew on a difficulty; `Bot` implements them with the calls the old code made. The SampleBot's
    Act 5 quests and `TheEnd` stay as forwarders, its `ClearAreaQuest` forwarder makes `SiegeOnHarrogath` for Shenk
    (types, ids, titles and reward givers unchanged), and `QuestRunner.Run` ends with `NextDifficulty.Advance` (then runs
    itself again, as before) until the `CompleteGame` goal of stage 59 has it among its candidates. Departures, and why:
    both tactics are held and asked by their quests, not registered in the `BossFighter`'s chain, as the tactics of
    stages 56 and 57 (the Ancients are three, woken by the altar; Baal is placed nowhere the chain's walk could reach until
    the waves are beaten); the forwarder of Eve of Destruction (one, in the static quest list) keeps its bot's
    `BaalWavesTactic`, so the waves stay begun over a trip to town and back as the static did; the travel into the
    throne stays in the quest and the waves in the tactic, the "to Baal's throne" line before the travel as before; the
    catch of the stop as the red portal's click is checked moved with `TheEnd` (`NoSwallowedInterruptsTests`' list
    entry moved with it). Tests: `Act5QuestsTests` (26, over the act quests' fake, which gains the stage's seam members:
    the Siege's shape; the cages nearest first and Qual-Kehk, the cage that met the goal; Anya seen, the potion, the thaw
    and the scroll, Anya by Drehya's start, no potion, no Anya; the red portal, Nihlathak and Anya, the halls explored,
    no portal; the altar and the Ancients nearest first, awake already, not waking, no altar, the tactic's `CanUse` and
    test; the waves beside the throne, the portal and Baal, the chamber straight for Baal, the waves kept begun for the
    same tactic and not for a new one, the portal not opening, the tactic's `CanUse`; the end with Tyrael and the red
    portal, outside the chamber and with no portal; the next difficulty from the selection and by a new game, nothing
    beyond Hell, a game not started, its readiness; `Act5Quests.All`'s order); the quest, activity, goal and
    architecture tests green. Built and unit-tested only, as this run asked.
    Deferred live check: a `--trail` run of Act 5 with a quest-done screenshot for each: Shenk ("Act5SiegeOnHarrogath: to
    BloodyFoothills for Siege Boss.", his fight, Larzuk); the Rescue ("Rescue on Mount Arreat: 15 cages in the Frigid
    Highlands.", each cage nearest first, the "cage N opened" screenshots, Qual-Kehk, the quest log's picture); the Prison
    of Ice ("Prison of Ice: Anya is placed at ...", Malah's potion, the "Anya thawed" screenshot, the scroll from Malah
    and read in town); the Betrayal (Anya's red portal, "Nihlathak killed" screenshot, Anya's personalizing); the Rite
    of Passage (the altar, the "the Ancients" and "the Ancients beaten" screenshots); the Eve of Destruction (her place
    beside the throne, the waves, "the waves beaten" screenshot, the portal, the "Baal killed" screenshot, "the goal is
    met"); then the end: "Normal is done: on to Nightmare.", Tyrael, the "the red portal" screenshot, the end cinematic
    skipped, "The end: at the character selection.", the "Nightmare begun" screenshot and the first Nightmare quest
    chosen; the panel naming each quest as before; no new Idle or Slow lines.

59. **GameAgent.** The facade and its easy methods (`Travel.ToAsync`, `Npcs.TalkToAsync`, `Acts.CompleteAsync`,
    `Runewords.ObtainAsync/ObtainBestAsync`, `agent.RunAsync`), and `Goals.CompleteGame/CompleteAct/ReachLevel/ObtainRuneword`.
    *Working:* `CompleteGame` reproduces the catalogue (test). *Verify:* `d2dotnet run act 2` from a script, live.
    *Done:* `GameAgent` (the root namespace), grouped by noun: `State` (pure reads: the player, the town, the act, the
    difficulty, the items, a quest's status), `Travel.ToAsync` and `WalkToAsync` (someone seen, else where the level places
    them), `Npcs.TalkToAsync` (to the NPC's town first, `TownNpcs.NpcTown`), `Combat.ClearAreaAsync` and `KillAsync` (by
    monster id, the boss fighter's tactics), `Items.PickUpNearbyAsync`, `Town.VisitAsync` and `PortalHomeAsync`,
    `Runewords.Best` (the planner's first wanted plan), `ObtainAsync(name, forMercenary)` and `ObtainBestAsync`,
    `Quests.CompleteAsync` (every part the catalogue has of the quest), `Acts.CompleteAsync`, `Session.NewGameAsync`, and
    `RunAsync(activity)` / `RunGoalAsync(goal)` through the `GoalRunner` and its interrupt handlers (with the town chores
    before each try, as every activity of the runner). `Quests.QuestCatalog` (`Build` makes `Act1Quests.All` to
    `Act5Quests.All` one after another; `QuestScope.AllQuests` or `RequiredQuests`, the act bosses and what leads to them
    with each act's rewards, waypoints and way east; `ForDifficulty`, `ForAct`, `Find`, and the `NextDifficulty` kept per
    scope). `Goals.Goals`: `CompleteGame(upTo, scope, catalog, extras)`, `CompleteDifficulty`, `CompleteAct`,
    `ReachLevel(level, levelling)` (`LevellingActivity.Reached`), `ObtainRuneword(obtain, helpers)` and `Only(activity)`;
    `PlacedActivity` puts an extra first or right after a catalogue activity. `Activities.ObtainRunewordActivity` (ready
    with the runes owned and a carried base, not yet naming the missing runes or base, blocked for a name no runeword has;
    made by the crafter in town, `RunewordCrafter.Make` public for it). Seam `ILegacyAgent` (the town visit as `--town`
    makes it, the town portal home), implemented by `Bot`. The SampleBot's `QuestRunner.Agent` builds the agent round the
    bot (the library's catalogue, made once, run by its own runner), and `D2_RUN="act 2"` (`AgentScript`: `act N`,
    `quest`, `travel`, `talk`, `kill`, `town`, `runeword best|<name> [mercenary]`, `game`) runs a command through it,
    until `d2dotnet run` of stage 67 takes the commands over. Departures, and why: the methods are async in name and
    synchronous underneath until stages 60 to 64 (each runs on the caller's thread and its task is complete when it returns,
    a throw the task's as an async method's, the token looked at before the step; no `catch`, so no interrupt is
    swallowed); the agent is made round the SampleBot's seams and runner, not resolved from a game scope, until the host
    (stage 65); the catalogue and the extras are given to the goals, not read from the `ActivityContext` (still the
    reporter's), and the extras are placed where the bot's list had them (the gold farming first, the Countess runs after
    Akara's respec), the respec, rewards and waypoints keeping their places in the acts' lists, since the selector takes
    the first that is due and putting them first would change what she does next (section 9's sketch put them first);
    one catalogue for every difficulty (she does every quest on each); a runeword is asked for by its name in runes.txt
    (`"Insight"`), the facts library having no runeword enum; `RunGoalAsync` beside `RunAsync` (the public API analyzer
    refuses two overloads with optional parameters); `Npcs.ChooseAsync` and `Town.PortalBackAsync` are left out until the
    dialog's and the portal's services move; the SampleBot's own quest loop (`QuestRunner.Run`, its legacy list and
    `NextDifficulty.Advance`) is unchanged, since running `CompleteGame` there would drop the per-difficulty resets of
    `Run` and its end lines, a behaviour change for its own commit when the host takes the loop over (stage 65). The
    runner seam of `QuestRunner` now names an activity by `IQuestActivity.Quest` and `IFundsActivity` instead of casting
    to the old quest, the same title, potions rule and picture names for every adapted quest, so the agent's library
    activities run through it. Tests: `GoalsTests` (10: `CompleteGame` reproduces `QuestRunner.Quests` id for id with the
    errands' kinds and titles, then `NextDifficulty`; the next difficulty only below the last; achieved on the last
    difficulty; the required scope; `CompleteAct`; `Find`; the extras' places; `ObtainRuneword`, `ReachLevel`, `Only`) and
    `GameAgentTests` (12, over the act quests' fake and a runner with its handlers); the golden `QuestRunner_next` and
    `GoalRunner_picks_in_QuestRunner_order` unchanged. Built and unit-tested only, as this run asked.
    Deferred live check: `D2_RUN="act 2"` with `--trail` from a character in Act 2 (or `D2_RUN="act 1"` from a fresh one):
    "D2_RUN \"act 2\": done." after each Act 2 quest in order (Radament, the cube, the staff, the amulet, the Horadric
    Staff, the Summoner, the Seven Tombs, the rewards, the waypoints, Meshif's boat), each quest's start and done
    screenshots named by its quest id as in a normal run, the town chores before each, the panel naming each quest as a
    player would; an interrupt on the way (a retreat or a death) handled as in a normal run and the act carried on; then
    `D2_RUN="talk Akara"` from Lut Gholein (to the Rogue Encampment by waypoint, her dialog opened) and
    `D2_RUN="runeword best"` in town (a runeword made or "not done" with the reason in the log); no new Idle or Slow lines.

60. **Async: World and Steps.** Replace `Clock.Sleep` with `await Clock.DelayAsync` and synchronous members with
    async ones in these namespaces. Callers above use `SyncBridge.Run`, the only sync-over-async allowed (safe
    because the bot thread has no `SynchronizationContext`; documented on the type). The heartbeat at waits (stage 23)
    belongs to a thread: an awaited wait takes the calling thread's safe point as it begins, so a wait made after an
    `await` resumed on a pool thread does not beat; before the first awaited wait moves off the bot's thread, the safe
    point becomes the flow's (an `AsyncLocal` set by `BeatOn`, with the flow suppressed where the bot starts its
    probes' threads), pinned by a test that awaits twice and still beats.
    *Verify:* the live click list of stage 17.
    *Done:* World: `GameClock`'s safe point is the flow's as well as the thread's: `BeatOn` also sets it on the calling
    flow (an `AsyncLocal`, given back when the scope ends, and no longer beaten by a flow that kept it after), so an awaited
    wait that went on on a pool thread beats the heartbeat of the thread that began the flow and is shown as that thread's
    wait (`WaitOn`, which the idle log reads); a dedicated thread that inherited the flow (a probe, the hover writer) never
    takes it, only the thread that began it and a pool thread (where an await resumes). `DetachedStart.Run` starts a
    thread, timer or pool work with the flow suppressed: the SampleBot's watchdog timer, hang probe, idle log, gap log,
    screenshot saving, proof trail timer, overlay and snapshot recorder threads, and the library's hover writer and
    click writer start through it. `SyncBridge.Run` (World, documented on the type: no `SynchronizationContext` on the
    bot's thread, a caller's set aside for the run; the task's own exception thrown) is the only sync-over-async, and
    `GetAwaiter().GetResult()` is banned elsewhere in the automation projects and the SampleBot (BannedSymbols.Waits.txt);
    the `AgentScript` goes through it. Steps: `IUnitTargeter.InteractAsync` (the memory targeter's two waits awaited, its
    writer awaited at the end; the screen search, which waits on nothing, complete when it returns),
    `ISkillCaster.SelectRightAsync` and `PressOrCastAsync`, `ISkillHotkeys.EnsureBoundAsync`, `IWaypointMenu.ChooseAsync`
    and `CloseIfOpenAsync`, and the panels' members that wait (`CubePanel`, `GameUi.SpendStatPointAsync`,
    `SpendSkillPointAsync`, `ClosePanelsAsync`, `GoldDialog`, `ImbuePanel`, `InventoryPanel.OpenAsync`/`CloseAsync`,
    `NpcDialog.ChooseOptionAsync`/`ChooseOptionByKeysAsync`, `StashPanel`, `VendorPanel`, `WaypointPanel`), each wait
    `await clock.DelayAsync` with the same duration and name, a token passed down; nothing else changed. Their callers
    above (Combat, Movement, Navigation, Survival, Town, Items and the SampleBot) call them through `SyncBridge.Run`, one
    call each, until their own stages. Departures, and why: the members that do not wait stay synchronous (the clicks on a
    panel, `IUnitTargeter.Hold`, whose hover writer waits on its own thread, the input itself, as section 5.2 has them);
    `NpcDialog.Open` and `Close` stay synchronous pass-throughs to the `ILegacyNpcDialog` seam (the bot's walk and click,
    which turn asynchronous with Interaction at stage 63); `SkillHotkeys` keeps its `closePanels` callback an `Action`
    (the SampleBot's own panels close it); `IGameClock.Sleep` stays for the namespaces above until stage 64. Tests:
    `FlowSafePointTests` (4: a wait awaited twice still beats after resuming on a pool thread, the second wait shown as
    the bot thread's, pool work and a timer started off the flow never beat, the flow's point ends with its scope) and
    `SyncBridgeTests` (3: the result, the task's own exception, a caller's context set aside and given back); the test
    fakes of the caster and the waypoint menu answer the async members. The automation tests pass but
    `DecisionGoldenTests.Teleport_decisions`, which already failed before this stage (it calls the bot's `NextTeleport`,
    moved into the `Walker` at stage 28 or later). Built and unit-tested only, as this run asked.
    Deferred live check: a `--trail` run from town through the waypoint (the act's tab and the row clicked), a shop
    (Trade picked by the keys, potions bought), the stash (tabs, gold in and out), the cube (a transmute) and a fight with
    a skill selected and a town portal cast (the click list of stage 17, the same clicks and waits in the same order as
    before the stage); in the log no new Idle or Slow lines (an awaited wait is the same length: compare the waits'
    lengths with stage 1's baseline), the heartbeat's gap log silent during the panels' waits (the safe point beats
    from the pool thread), the stop key (End) honoured inside a shop's waits, and the idle log naming the panels' waits
    ("Shop.Buy", "UseWaypoint", "StashPanel.ShowTab") as the bot thread's.

61. **Async: Movement and Navigation.** The same. *Verify:* the travel run of stage 32.
    *Done:* Movement: `IMobility.MoveToAsync` and `IMovement.MoveToAsync`/`EscapeAsync`/`MoveAsync` (the questions `Can`,
    `Has` and `RequiredSkills` stay synchronous); `DefaultMovement` awaits each mobility in turn; `CastBlinkMobility.CastToAsync`
    and `TimedHopAsync` (its cooldown, the animation's rest and the 60 ms polls awaited on the clock, the caster's
    `SelectRightAsync` awaited, no longer bridged), `TeleportMobility.TeleportToAsync`/`TimedTeleportAsync`,
    `LeapMobility.LeapToAsync`, `WalkMobility.FollowPathAsync` and `MoveToAsync` (the straight run's and the walk's 120 ms
    awaited). Navigation: `IAreaTransitionWaiter.WaitWhileInAsync`/`WaitForAreaAsync`/`WaitWhileLoadingAsync`,
    `Walker.WalkToAsync` (the interjections, the hops, the steps and the stuck chain awaited; the session given back in its
    `finally` as before), `InterjectionRunner.RunAsync` and `IInterjection.RunAsync`, `StuckChain.ResolveAsync` and
    `IStuckHandler.TryAsync` (the mercenary's 800 ms awaited), `DoorService.OpenBetweenAsync`, `WarpTraveler.TakeAsync`/
    `EnterWarpAsync` and `IWarpObstacleHandler.ClearAsync` (the lever's 1.5 s, the cover's 500 ms), `SeamCrosser.CrossAsync`,
    `LevelExplorer.ExploreAsync`, `WaypointTraveler.ActivateWaypointHereAsync`/`ActivateWaypointAsync`/
    `TakeWaypointTowardsAsync`/`UseWaypointAsync` (the menu's `ChooseAsync` and `CloseIfOpenAsync` awaited, no longer
    bridged), `ITravelLeg.TryTravelAsync`, `TravelState.TravelFirstToAsync` and `Traveler.TravelToAsync` (each leg awaited in
    turn, the first that takes her on ending the hop, as `Any` did). Each wait is `await clock.DelayAsync` with the same
    duration and name, a token passed down to it; nothing else changed. The seam's walk is `ILegacyMovement.WalkToAsync`,
    the bot's a plain forward to the `Walker`'s. Callers above (Combat: `BossFighter`, `HazardService` and the tactics
    that move; Interaction: `LootCollector`, `NpcInteractor`, `ObjectInteractor`; `MephistoMoatTactic`; `GameSessionManager`;
    `DeathRecovery`; `TownPortalService`) and the SampleBot's forwarders (`Bot.WalkTo`, `FollowPath`, `MoveTo`,
    `ExploreLevel`, `TravelTo`, `EnterWarp`, `WaitForArea`, `WaitWhileLoading`, `ActivateWaypointHere`, `ActivateWaypoint`,
    `UseWaypoint`, `TeleportTo`, `TimedTeleport`) call them through `SyncBridge.Run`, one call each, until their own stages.
    Departures, and why: an async method takes no `ref`, so the trip's time in casts a hop adds to is a `StrongBox<double>`
    (`TimedHopAsync`, `TimedTeleportAsync`; the bot's `TimedTeleport` keeps its `ref` over it); `WalkMobility`'s straight run
    is `MoveToAsync(Point, CancellationToken)` with no default token (the public API analyzer allows one overload with
    optional parameters, and `MoveToAsync(MoveContext, Point, ...)` is the interface's); `DoorService.OpenInWay` and
    `OpenBlocking` stay synchronous pass-throughs to the seam's object click (it waits in the bot, and turns asynchronous with
    Interaction at stage 63), as do the town portal trips and the new game the travel legs call (stage 63); the
    interjections, the door, give-up and portal-over-warp handlers and the legs that wait on nothing of their own implement
    the async members by running their verbatim bodies and returning a completed task. A walk inside a walk that goes
    through a synchronous caller (the pick-up on the way to a chest: the interjection, the seam, the bot's `LootCollector`,
    then `SyncBridge.Run` of the inner walk) blocks the pool thread the outer walk resumed on for the inner walk's length;
    safe (no `SynchronizationContext`, the flow's safe point beats the heartbeat), and gone when Combat, Interaction and Town
    turn asynchronous (stages 62 and 63). Tests: the moves', walk's and journey's tests await the async members; the test
    clock honours a cancelled token as the game clock does; new: a straight run, a step along a path and a teleport each end
    at their first wait when their token is cancelled, the moves hand their token to the mobility that moves her, a
    cancelled walk ends at its first step's wait and gives its session back, a leg that awaits ends the hop before the next
    leg is tried and gets the journey's token (the travel flag cleared after). The automation tests pass (1048) but
    `DecisionGoldenTests.Teleport_decisions`, which failed before this stage (stage 60's note). Built and unit-tested only,
    as this run asked.
    Deferred live check: the travel run of stage 32 under `--trail`: from town through a waypoint (the waypoint menu's tab
    and row, `UseWaypoint`'s wait for the area), a walk across a level with Teleport (the hops and the trip's line "Teleported
    N times ... a cast X s, between hops Y s" with the same times as before), a seam crossed (`CrossAsync`), a warp taken
    (stairs, a cover or lever if met: "Pulling the lever", "Opening the ... over the warp"), a pick-up and a chest on the way
    (the walk inside a walk, its session given back), a stall resolved (the mercenary's 800 ms or a side step), an explored
    level (the rooms' lines) and the portal home; in the log no new Idle or Slow lines (an awaited wait is the same length:
    compare the waits' lengths with stage 1's baseline), the heartbeat's gap log silent during the walk's waits, the idle
    log naming "FollowPath", "TeleportTo", "TimedTeleport", "WaitForArea" and "WaitWhileLoading" as the bot thread's
    waits, and the stop key (End) honoured mid-walk.

62. **Async: Combat and Survival.** The same. *Verify:* the boss run of stage 36.
    *Done:* Combat: `IFightTactic.TryAsync` (a `ValueTask<TacticResult>`, as section 5.3 has it; `SummonerPriority` and
    `CasterMeleeGiveUp`, which wait on nothing, answer at once with their verbatim bodies), `FightEngine.TickAsync` and
    `FightAsync` (each tactic, the survival check and the mercenary's kind awaited in the same order), `IAttackStrategy.AttackAsync`
    (`SkillTableAttack`: the select, the hook before the aim, the swing, the burst's 40 ms clicks, the staff's 250 ms and the
    survival check inside a burst awaited), `IAttackTactics.BeforeAttackAsync` (`SorceressMeteorTactics`, `CorpseExplosionFollowUp`,
    `FightBuffs`; `AttackTacticsChain` awaits them in turn, the first that casts ending it, as `Any` did), `IPackOpener.OpenOnPackAsync`,
    `SkillCast.AtSelfAsync`/`AtSpotAsync`/`AtUnitAsync`/`HoldAsync`, `MeleeSwing.SwingAsync`, `WeaponSwapCast.AtUnitAsync`,
    `IBuffStrategy.KeepUpAsync` and `ISummonStrategy.MaintainAsync` (as section 5.3 has them), `HazardService.StepOutOfFireAsync` and
    `DodgeLightningAsync`, `IBossTactic.FightAsync` with `BossFighter.FightAsync` (still Boss.Fight's bool) and `AreaClearer.FightNearbyAsync`;
    the caster's select, the hotkeys' binding, the moves, the escapes, the door and the walks up to a boss awaited instead of
    bridged. Survival: `SurvivalCheck.CheckAsync` (the drinks and the wait for mana awaited; the throws the same, out of the
    awaited task), `PotionDrinker.DrinkFromInventoryAsync` and `DrinkAsync` (the panel's opening and closing awaited),
    `DeathRecovery.ComeBackAsync`/`RespawnAsync`/`RecoverAtStartAsync` and `CorpseRecovery.PickedUpAsync`. Each wait is
    `await clock.DelayAsync` with the same duration and name, a token passed down; nothing else changed. Seams: `ILegacyCombat.FightAsync`,
    `ILegacyFight.MoveToAsync` and `DrinkIfNeededAsync` (the bot's: the engine's fight, the walk's straight run, and the
    repairs and mercenary before the awaited check), and `ILegacyWalk.FightNearbyAsync` and `MeteorAtAsync` (the bot's: the
    clear and the pack opener), so the `Walker`, the `LevelExplorer` and the oncoming threat's and buffs' interjections await
    the fights and casts on the way: the walk inside a walk through a synchronous caller that stage 61 noted no longer goes
    through a fight. Callers above (`GameSessionManager`'s come-back) and the SampleBot's forwarders (`Bot.Fight`,
    `FightNearby`, `DrinkIfNeeded`, `StepOutOfFire`, `DodgeLightning`, `ComeBackFromDeath`, `Respawn`, the corpse's pickup,
    `TopUpMana`'s and `InventoryPanel.Drink`'s potion, the boss fights of the quests and farming, `RecoverAtStart` in
    Program.cs) call them through `SyncBridge.Run`, one call each, until their own stages. Departures, and why: the act's
    boss tactics (`CouncilTactic`, `MephistoMoatTactic`, `DiabloSealsTactic`, `AncientsTactic`, `BaalWavesTactic`) fight
    through the bot's synchronous steps until the quests' stage (64): their `FightAsync` runs the verbatim `Fight` and
    returns a completed task, and the quests that call `Fight` directly keep it; `Retreat.ToTown` and `CorpsePickupHandler`
    stay synchronous, as they wait on nothing of their own (the portal home, the walk home, the healer and the corpse's pickup
    are the bot's, turning asynchronous with Town, Interaction and Session at stage 63); the portal opened where a boss is
    first seen stays an `Action` (the town portal is stage 63's); the belt's key press (`DrinkFromBelt`) waits on nothing and
    stays synchronous; the attack keeps its members' shape of stage 36 (her as read, not a `FightContext`; the skill, not an
    `AttackChoice`). Tests: the tactics', the engine's, the attack's, the hooks', the boss fighter's, the clear's, the death's
    and the corpse's tests await the async members (`Assert.ThrowsAsync` where a throw is expected); the fakes of
    `IFightTactic`, `IAttackStrategy`, `IAttackTactics`, `IBossTactic`, `ILegacyCombat`, `ILegacyFight` and `ILegacyWalk`
    answer the async members; new: the tick hands the fight's token to each tactic it asks, a tactic that awaits ends the
    tick before the next is asked, a cancelled fight ends at its tactics' first wait with no closing line, the hooks before
    the aim are awaited in turn and the first that casts ends them, no pack opener casts nothing, and a cancelled come-back
    from death ends at its first wait with the death guard on again. The automation tests pass (1055) but
    `DecisionGoldenTests.Teleport_decisions`, which failed before this stage (stage 60's note). Built and unit-tested only,
    as this run asked.
    Deferred live check: the boss run of stage 36 under `--trail` (Blood Raven or Andariel: the walk up to her, "found",
    the fight of 120 s rounds, the portal left standing in an act boss's level, "killed"), with a pack fought on the way
    (the walk's `FightNearbyAsync`: the oncoming threat's fight, the pack where a hop lands with the Meteor first when
    she has it, "a Meteor at ... then fighting them from here first"), the fight's tactics live (a lightning dodge or a
    step out of fire, a kite, a clear shot, the attack's burst: the same casts per second and "Slow attack start" lines
    no more often than before), a potion drunk from the belt and one from the inventory (the panel opened and closed),
    the buffs and summons cast on arrival and before the boss for a class that has them, and a death (Esc, the new game, the
    corpse picked up and "all her gear is back"); in the log no new Idle or Slow lines (an awaited wait is the same length:
    compare "ClassCombat.Attack", "Fight", "DrinkIfNeeded", "ComeBackFromDeath" and "CorpseGuard.PickedUp" with stage 1's
    baseline), the heartbeat's gap log silent during the fight's waits, the idle log naming those waits as the bot
    thread's, and the stop key (End) honoured mid-fight.

63. **Async: Town, Items, Interaction, Session.** The same. *Verify:* a full town visit and a death.
    *Done:* Town: `ShopService` (`OpenTradeAsync`, `ChooseOptionAsync`, `ChooseOptionByKeysAsync`, `BuyThisAsync`, `BuyAsync`,
    `AllGoodsAsync`, `OpenPotionShopAsync`), `TownWaits.WaitAsync` (each service's own `WaitAsync` with it), `GoldService`
    (`StashGoldAsync`, `WithdrawGoldAsync`, `WithdrawForPotionsAsync`), `HoradricCube.TransmuteAsync`/`EmptyCubeAsync`,
    `IdentifyService.IdentifyAsync`, `MercenaryService` (`HireMercenaryAsync`, `GearMercenaryAsync`, `HireWithSaleGoldAsync`
    and their steps), `RepairService.RepairAsync`, `RestockService` (`BuyPotionsAsync`, `BuyScrollsAsync`, `BuyKeysAtKeyVendorAsync`,
    `BuyKeysAsync`, `CubeRejuvenationsAsync`), `StashService` (`TakeAsync`, `StoreTreasuresAsync`, `StoreStackedAsync`, `OpenAsync`,
    `TakeUpgradesAsync`, `SwapOutWorseAsync`), `TownPortalService` (`TownPortalHomeAsync`, `TakePortalBackAsync`,
    `EnterTownPortalAsync`, `OpenPortalHereAsync`, `ReturnThroughPortalAsync`, `CastTownPortalAsync` and the step clear of the
    arrival) with `ITownPortalTrips`, `TownTripCheck.SellingTripAsync` and `CubeUpgrades.RunAsync`. Items: `BaseHunter`
    (`InspectShopsAsync`, `HuntBasesAsync`, `BuySwapCurseAsync`) and `RunewordCrafter.MakeAllAsync`/`MakeAsync`. Interaction:
    `NpcInteractor` (`TalkToAsync`, `OpenDialogAsync`, `CloseDialogAsync`), `ObjectInteractor.UseObjectAsync`, `LootCollector`
    (`PickUpNearbyAsync`, `RecoverQuestItemsAsync`), `ShrineUser.UseNearbyObjectsAsync`, `Cinematics` (`WaitThroughCinematicAsync`,
    `SkipArrivalAsync`, `SkipEndAsync`) and the steps' `NpcDialog.OpenAsync`/`CloseAsync`. Session: `IGameLifecycleHandler`'s
    `BeforeLeavingAsync`/`AfterEnteringAsync` (a `ValueTask`, the handlers awaited in their order), `GameEntry` (`PassTitleScreenAsync`,
    `SelectOfflineCharacterAsync`, `EnterFromCharacterSelectionAsync` and its waits) and `GameSessionManager` (`NewGameAsync`,
    `NewGameOnAsync`, `StartFromCharacterSelectionAsync`, `LeaveForOnlineSelectionAsync`, `SaveAndExitAsync`); with them stage 62's
    departures closed: `Retreat.ToTownAsync` (the portal home and the walk home awaited), the portal opened where a boss is
    first seen (`BossRounds.FightAsync`'s `whenFound`, now a `Func<CancellationToken, Task>`), `DeathRecovery`'s new game, the
    doors (`DoorService.OpenInWayAsync`/`OpenBlockingAsync`), the walk's loot and shrine interjections and the travel's legs
    (the portal trips and the new game) awaited. Each wait is `await clock.DelayAsync` with the same duration and name, a token
    passed down; nothing else changed. Seams: `ILegacyNavigation` (`UseObjectAsync`, `InteractAsync`, `CloseDialogAsync`),
    `ILegacyMovement.DrinkIfNeededAsync`, `ILegacyWalk.PickUpNearbyAsync`/`UseNearbyObjectsAsync`, `ILegacyMercenary.TravelToAsync`,
    `ILegacyNpcDialog.OpenDialogAsync`/`CloseDialogAsync`, `ILegacySession.CloseDialogAsync`, `ILegacyRetreat.TownPortalHomeAsync`/
    `TravelToAsync`, `ILegacyAgent.TownPortalHomeAsync`, `ILegacyTownPortal` (`UseObjectAsync`, `InteractAsync`, `DrinkIfNeededAsync`,
    `FightNearbyAsync`, `TeleportToAsync`) and `ILegacyTownServices` (`CloseDialogAsync`, `UseObjectAsync`, `PickUpNearbyAsync`);
    the bot answers them with the library's async members (the click through memory as `ClickTargets.InteractAsync`, its
    `Interact` bridging it). The SampleBot's forwarders and callers (`UseObject`, `TalkTo`, `OpenDialog`, `CloseDialog`,
    `UseNearbyObjects`, the portals, the pick-up, the cinematics, the cube, the shops, the gold, the identify, the repair,
    the restock, the stash, the mercenary, the base hunt, the runewords, the new games of the quests and farming, and the
    title screen and character selection in Program.cs) call them through `SyncBridge.Run`, one call each, until their own
    stages. Departures, and why: `TownTripCheck.NoRoomFor` stays synchronous and bridges `SellingTripAsync`, as it is asked
    inside the pick-up's filter (a LINQ predicate); `CorpsePickupHandler`'s async members run its verbatim synchronous bodies
    (the corpse's pickup is the bot's `PickUpCorpse`) and return a completed task; the bot's `ClosePanels`, `ClearCursor`,
    `MakeRoomFor`, `PickUpCorpse`, `HealInTown`, `SellingVisit`, `SellLootToSmith` and `ClickUnit` behind the seams stay
    synchronous (bot code, the activities' stage); `ILegacyQuestSteps` and `ILegacyActQuests` and `GameAgent`'s other steps
    stay synchronous until stage 64, the bot bridging the library's async members behind them; `ObtainRunewordActivity`
    bridges the crafter until stage 64. Tests: the interaction's, the portals', the retreat's, the death's, the doors', the
    items' and the travel's tests await the async members (`Assert.ThrowsAsync` where a throw is expected); the fakes of the
    changed seams, of `IGameLifecycleHandler` and of `ITownPortalTrips` answer the async members around their recorded
    bodies; new: the retreat hands its token to the portal home and to the walk home, and the trip back through the portal
    hands its token to the portal's click. The touched classes' tests (277) and the architecture tests pass. Built and
    unit-tested only, as this run asked.
    Deferred live check: a full town visit under `--trail` (the stash's gold, Cain's identify, the repair, the potions,
    scrolls and keys bought, the mercenary hired or geared, the cube's upgrades and rejuvenations, the shops looked over and
    the base hunt, a runeword made when the runes are there, the dialogs opened and closed, the portal back taken) and a
    death (Esc, the new game with its handlers in order, the portal forgotten, the skill keys bound, the corpse picked up and
    "all her gear is back"); in the log no new Idle or Slow lines (compare the town's waits, "UseObject", "TalkTo",
    "OpenDialog", "PickUpNearby", "TownPortalHome", "NewGame" and "SaveAndExit" with stage 1's baseline), the heartbeat's gap
    log silent during the town's waits, the idle log naming those waits as the bot thread's, the panel's steps named as
    before, and the stop key (End) honoured mid-visit.

64. **Async: Activities, Quests, Goals.** The same; delete `SyncBridge`. *Verify:* a live run of Acts 1 and 2.
    *Done:* the activities (`IActivity.RunAsync`, `ITownTask.RunAsync`, `QuestActivity.RunAsync`/`RunQuestAsync`,
    `RewardsActivity`, `TravelEast`, `ObtainRunewordActivity`), the quests' steps (`QuestSteps.RunAsync`, the steps' bodies
    and `VisitAllPresets`'s `Func<ObjectId, CancellationToken, Task>`), the goals (`GoalRunner.RunAsync`, the interrupt
    handlers' `HandleAsync`) and `GameAgent` are asynchronous, as are the seams they call (`ILegacyQuestSteps`,
    `ILegacyActQuests`, `ILegacyGoalRunner`, `ILegacyAgent` and the rest stage 63 left synchronous); the SampleBot's
    `IQuest.RunAsync` and every quest, `ChoresTask` (its run a `Func<TownVisit, CancellationToken, Task<TownTaskResult>>`,
    with async `Do` and `Changes` beside the synchronous ones), the bot's forwarders (`ClosePanels` aside),
    `CorpsePickupHandler`, the skill keys' handler, `AgentScript` and Program.cs's calls are awaited. `World/SyncBridge.cs` and
    its tests are deleted; every `SyncBridge.Run` became an `await`, each wait in an async method
    `await Clock.DelayAsync` with the same duration and name, a token passed down. BannedSymbols.Waits.txt bans blocking on a
    task with no exception left. Departures, and why: `NpcDialog.ChooseOptionUntilAsync` and `ChooseOptionByKeysUntilAsync` (the
    first forwarded by `ShopService.ChooseOptionUntilAsync`) take an awaited check, as `TravelEast`'s check waits through the closing
    cinematic; the `Func<bool>` overloads forward to them (a new name, as RS0027 forbids two optional-token overloads).
    `LootCollector.PickUpNearbyAsync` gathers the wanted items in a loop in the inventory's order, not a LINQ filter,
    because `IsWantedAsync`/`TownTripCheck.NoRoomForAsync` await the selling trip; the order after it is unchanged.
    `ILegacyAttack`/`ILegacyMovement.SkillKeyFailedAsync` and `ILegacyTownPortal.ClearCursorAsync` became asynchronous (the
    bot's bodies wait). `ILegacyNavigation.RepairTripIfDue` stays synchronous (it only sets a flag). `TimedTeleportAsync`
    adds to a `StrongBox<double>`, not a `ref double` (CS1988). The SampleBot's synchronous code that still sleeps (the
    overlay's thread, the probes' local functions) keeps `Clock.Sleep`. Program.cs's top-level statements pass
    `CancellationToken.None`, until the host's token of stage 65. The test fakes answer the async members around their
    recorded synchronous bodies; `FlowSafePointTests` block the bot's thread on its flow by hand, as the main thread is under
    an async Main. Tests: every test awaits the async members (`Assert.ThrowsAsync` where a throw is expected; the walk's
    and the travel's callbacks inside an errand, a pick-up or a leg are `Func<Task>`); new: `AsyncAllTheWayTests` (no
    `SyncBridge` type or call, the ban names no exception, the activities', town tasks', handlers', runner's and quests' runs
    return a task and take a token). The solution compiles; the automation tests outside the Maps oracles pass but for
    `DecisionGoldenTests.Teleport_decisions`, which fails the same at the stage's start (its `NextTeleport` is gone from the
    bot since an earlier stage). Built and unit-tested only, as this run asked.
    Deferred live check: a run of Acts 1 and 2 under `--trail` (every quest of both acts, the town visits, a death if one
    comes, Travel East to Lut Gholein with Warriv through the closing cinematic, the pick-up sending her to sell when
    she has no room); in the log no new Idle or Slow lines against stage 63's run, the heartbeat's gap log silent, the
    idle log naming the waits as the bot thread's, the panel's steps named as before, and the stop key (End) honoured
    mid-quest.

**Phase H: host, tools, overlay, cleanup**

65. **Generic Host.** Program.cs becomes section 9; `BotOptions` from configuration with the old flag names;
    `GoalHost`; Watchdog, HangProbe, IdleMonitor and ProofTrail as hosted services; the exit codes kept.
    *Working:* `supervise.sh` runs the same exe. *Verify:* a cold start (launch, title screen, offline character,
    game) and a full act.
    *Done:* Program.cs is the Generic Host (`Host.CreateApplicationBuilder`, Microsoft.Extensions.Hosting in the SampleBot
    alone): `BotOptions` bound from the section `Bot`, the command line by its old flag names (`BotOptions.Arguments` turns
    each flag into `--flag=true` and the first word that is no flag into `--install=<folder>`, then `AddCommandLine` with
    `BotOptions.Switches`, as `AddCommandLine` alone takes the word after a flag for its value), D2_RUN and D2_HANG through
    `BotOptions.FromEnvironment`; the host's own log providers cleared (the bot's lines are `Bot.Log`'s), `ValidateScopes`
    and `ValidateOnBuild` on. `GoalHost` (a `BackgroundService`) runs Program.cs's run moved verbatim into `GoalHost.Run.cs`
    (the offline probes, the launch, the hook, the title screen and the character selection, the game's provider and the
    bot, the probes, the run) with the host's stop token, then stops the host; `GoalHost.ExitCodeAsync` gives Program.cs
    the run's exit code, kept as it was (0 done, 1 not started, 2 stopped or fled; 1 too when Ctrl+C, the host's stop,
    cancelled the run), and throws a failed run's exception again, so the process ends on it as before
    (`BackgroundServiceExceptionBehavior.Ignore`: the host neither logs nor swallows it). The watchers are hosted services
    of the SampleBot (`BotHostedServices.cs`), their bodies moved verbatim from Bot.Diagnostics.cs: `Watchdog` (the 45 s
    watchdog and the heartbeat's gap log of section 7.1), `HangProbe`, `IdleMonitor` (with `IdleWaits`) and
    `ProofTrailService` (`--trail`, `ProofTrail.Stop` as the host stops); each registers with `RunningBot` as the host
    starts, and `GoalHost` calls `RunningBot.Started(bot)` on the bot's flow right after `Clock.BeatOn`, where Program.cs
    started them, so the idle log's "bot thread" is still the one whose waits are the heartbeat's safe points.
    `ProcessTuning` (D2Dotnet.Automation.Windows, section 8.1: the 1 ms timer and no system sleep, undone on dispose) is
    made by Program.cs on the main thread. Departures, and why: the game's provider (process, reader, window, input, bot,
    quests) is still built inside the run once she is in a game, not in the host's container, as its singletons exist only
    after the launch, the hook and the character selection (section 7.3's steps 1 and 2; merging them into one container
    is for the game scope's rework); the watchers stay the SampleBot's, not D2Dotnet.Automation.Diagnostics', as they read
    the bot (its reader, monsters and screenshots) and the library never references Microsoft.Extensions.Hosting; section
    9's `AddWindowsGameInput`, `AddProofTrail`, `AddOverlay` and `AddActivity` registrations wait for their stages (the
    overlay is stage 68). `ProcessTuning` is made before the offline probes too (before, only after the hook), and
    `SetThreadExecutionState` must be called from the main thread: it is the calling thread's, and the run now goes on
    pool threads. The trail starts with the other watchers, just before the missiles' line and the overlay (before: just
    after the overlay). The game's folder is the first word that is no flag (before: the first word left once the known
    flags were taken out, so an unknown `--x` or `--ui-flags` first was taken for the folder). The probes' other D2_*
    variables are still read where they are, until stages 66 and 67. Tests: `GenericHostTests` (no arguments are the old
    defaults; each old flag sets its option alone; flags side by side never take each other as a value; the game's folder
    wherever it stands; unknown words left out; D2_RUN and a whole D2_HANG from the environment, anything else ignored;
    the watchers start with the bot in registration order, at once when the bot already plays, on the starter's thread);
    `GameClockTests` reads `IdleMonitor.IdleWaits`; `NoSwallowedInterruptsTests` names `GoalHost.Run.cs` for the run's
    catches. The solution compiles; the new and architecture tests pass. Built and unit-tested only, as this run asked.
    Deferred live check: under `supervise.sh` with `--trail`, a cold start (the game closed: launched through Battle.net,
    the title screen passed, the offline character selected, a game entered) and a full act; the console shows the bot's
    lines only (no host lines); the trail folder appears with a picture every 3 s and at each key moment; the watchdog,
    hang probe, heartbeat gap and idle lines appear as before (the idle lines still naming the bot thread's waits;
    `D2_HANG=50` proves the watchdog after 45 s and the hang probe among monsters); `--plan` beside the running bot still
    runs read-only; the exit codes (End: 2 with the "Stopped:" line; Ctrl+C: 1 with "Stopped: the host is stopping.";
    another bot running: 1); and the computer does not sleep during a long run (`powercfg /requests` lists the SampleBot).

66. **Tools I.** `D2Dotnet.Tools` with `IDiagnosticCommand { Name; bool SendsInput; RunAsync }`; the offline probes
    (D2_LAYOUT, D2_FILES, D2_COLUMNS, D2_ROWS, D2_TYPES, D2_ACTMAP, D2_LEVELMAP, D2_ROOMS, D2_RAW, D2_PRESETS,
    D2_ACT2) and the read-only live ones. The single-instance lock is taken exactly when `SendsInput` is true.
    *Verify:* each command against the install; a read-only probe while the bot runs.
    *Done:* `src/D2Dotnet.Tools` (net10.0-windows Exe, run from the repository with `dotnet run --project
    src/D2Dotnet.Tools`; it was made a dotnet tool `d2dotnet`, which cannot be packed for net10.0-windows, so it is none; referencing Automation and
    Automation.Windows, in D2Dotnet.slnx). `IDiagnosticCommand { Name; Usage; SendsInput; RunAsync(DiagnosticContext,
    DiagnosticArguments, CancellationToken) }`; `DiagnosticCommandRunner` runs the command whose name the first words spell
    (the longest), the rest parsed as positional words and `--option value`/`--option=value`/bare switches, `--install
    <folder>` the game's folder for every command, and takes the single-instance lock (`ISingleInstanceLock`;
    `MutexSingleInstanceLock` is the SampleBot's `Local\D2Dotnet.SampleBot`) exactly when `SendsInput` is true, refusing
    with the SampleBot's "Another SampleBot is running; stop it first." (exit 1) when it is held; `d2dotnet help` (or an
    unknown command) lists the commands. Moved verbatim with their comments, the console the context's output: `d2dotnet
    data layout|files|columns|rows|types` (D2_LAYOUT, D2_FILES, D2_COLUMNS, D2_ROWS, D2_TYPES), `d2dotnet map
    act|level|rooms|raw|presets|act2` (D2_ACTMAP, D2_LEVELMAP, D2_ROOMS, D2_RAW, D2_PRESETS, D2_ACT2; the specs keep their
    colon form, D2_SEED is `--seed`), and the read-only live probes, those the SampleBot's mutex let run beside a bot:
    `d2dotnet probe stats|keys|gear|runewords|path|near|flags|sockets` (D2_STATS, D2_KEYS, D2_GEAR with D2_GEARSTATS as
    `--stats`, D2_RUNEWORDS, D2_PATH with D2_BLOCKROW as `--block-row`, D2_NEAR with D2_SCAN/D2_SCANNEXT as
    `--scan`/`--scan-next`, D2_FLAGS, D2_SOCKETS). None sends input, so none takes the lock. The SampleBot no longer reads
    those variables: their blocks are gone from GoalHost.Run.cs, its mutex lets only `--plan` past, and D2_KEYS's share of
    the later bindings block (which D2_KEYS's own block always returned before) went with it, D2_BIND keeping it.
    Departures, and why: the live probes cannot use the SampleBot's `Bot`, so `LiveGame` gives them what they read of it,
    made from the same library types: the process attached without a hook and the reader with the offsets of the bot's
    data folder (`GameOffsets.LoadOrScan`, the offsets' warnings on the error stream), the offline-game check in the
    SampleBot's words, `Act` (the generated act; its first read sets the gear's difficulty and runeword bases as
    `Bot.Act`'s getter did), `GridHere` (the grid with the loaded rooms' collision laid over it, the differences noted on
    the error stream where the bot logged them), `Gear` (`GearEvaluator.FromProfiles` as `Bot.Items`) and `Runewords`
    (`RunewordPlanner` over the bot's socket file); the planner takes the `ILegacyTownServices` seam for the player it
    weighs for, which the tool answers with `ReadOnlyTownServices` (the player, the town, what she carries read; every
    action refused with `NotSupportedException`, as `NoInput` refuses sends), the one implementer of a seam outside `Bot`,
    going with the seam. The probes' player read is the reader's, not `Bot.Player`'s heartbeat (a look has no guards to
    run). The read-only probes D2_UI_FLAGS/`--ui-flags` and `--walls` stay for stage 67's `re` (the second takes a
    screenshot through the bot). Tests: `DiagnosticToolsTests` (the lock taken and let go exactly when the command sends
    input; a sender refused beside a bot, a read-only command run; the longest name wins and the rest are its arguments,
    `--install` reaching the context; help and unknown commands; duplicate names refused; a missing argument shows the
    usage without opening the install; the argument parsing; the mutex lets one holder in at a time; each of the 19 moved
    probes is a read-only command of its kind and no SampleBot source reads its variable). The solution compiles; the new,
    architecture and host tests pass. Built and unit-tested only, as this run asked.
    Deferred live check: against the install, `d2dotnet data layout`, `data files data/hd/ui/fonts`, `data columns levels`,
    `data rows levels:Name,Act`, `data types`, `map act Act3:3C4CF825:Nightmare`, `map level` with two points of a level,
    `map rooms`/`map raw`/`map presets` (with and without `--seed`) and `map act2 3CF40E7A` print what the D2_* variables
    printed (compare with the SampleBot of stage 65 on the same arguments); while the bot plays under `supervise.sh`, each
    `d2dotnet probe ...` (stats, keys, gear --stats, runewords, path x,y --block-row, near --scan 1, flags, sockets) runs
    beside it, prints as the variable did, installs no hook (no "Input hook" line, the bot's aim and Shift untouched, the
    bot playing on in its log and screenshots) and exits 0; `d2dotnet help` lists them; and the SampleBot started with
    D2_STATS=1 beside the running bot now refuses with "Another SampleBot is running" (the variable is no longer read).

67. **Tools II.** The input and composite probes (`d2dotnet run goto|visit|home|chores|orifice`) on L3/L4 types;
    the raw reverse-engineering probes under `d2dotnet re`. Delete the probes that aim by screen position or write
    the hover by hand (D2_HOVERCLICK, 1259-1270).
    *Verify:* `d2dotnet run visit Akara`, live.
    *Done:* `IGameCommand { Name; Usage; IsRun; RunAsync(GameSession, DiagnosticArguments, CancellationToken) }` in
    D2Dotnet.Tools, run in a `GameSession` (the `GameAgent` of the game she is in, the reader, the clock, the walkable grid
    of her level, the gear's judgements, the screenshot, the game's services), and `GameCommandRunner` (the longest name the
    script's words spell; the words split at line breaks when there are any, else at spaces; words that name no group are a
    `run` command, so D2_RUN="act 2" still works). On the library's L3/L4 types, moved with their comments (D2Dotnet.Tools'
    `GameCommands`): `run goto <Area:x,y> [--via <Area>]` (D2_GOTO, D2_VIA), `run visit <Area[:via]> [--dump <file>]`
    (D2_VISIT, D2_DUMP), `run home` (D2_HOME), `run chores` (D2_CHORES), and stage 59's AgentScript as `run act|quest|travel|
    talk|kill|town|runeword|game` (AgentScript.cs deleted; `IsRun`: they run as the bot's run, after the start, her corpse
    first, logged "D2_RUN ...: done"). The GameAgent gained what they called the bot for: `Travel.WalkUpToAsync(Point,
    arriveWithin = 3)` (the bot's walk with the fight on the way; not an overload of `WalkToAsync`, RS0026) and
    `Town.RetreatAsync(reason)` (the bot's own retreat, through a new member of the `ILegacyAgent` seam, which `Bot`'s
    public `RetreatAsync` implements). The read-only raw probes are `d2dotnet re ...` of the tool, `LiveProbeCommand`s over
    `LiveGame`, run beside a playing bot: `re ui-flags` (D2_UI_FLAGS and `--ui-flags`), `re walls` (`--walls`, its
    screenshot `LiveGame.Screenshot`, the window captured read only), `re warps`, `re mercs`, `re cursor`, `re quests`, `re
    collision` (D2_COLL), `re levels`, `re level-rooms` (D2_LEVELSCAN), `re room2`, `re room`; `BotOptions` lost `Walls`
    and `UiFlags`. Deleted, as they aimed by screen position or wrote the hover by hand (CLAUDE.md: a unit is clicked through
    `ClickTargets.Interact`): D2_HOVERCLICK, D2_CLICKWARP, D2_OPENDOOR, D2_CLICKBOX, D2_SWEEP and D2_HOOK (the hook's call
    counts went with it: its body peeked at screen points). The SampleBot reads no D2_* variable by name any more (D2_RUN and
    D2_HANG come through `BotOptions.FromEnvironment`). Departures, and why: (1) until stage 69 only the SampleBot can make a
    `GameAgent` (it is built round `Bot` and the migration seams), so the tool cannot play the game in its own process:
    every command that plays it is, in the tool, a `SampleBotCommand` that starts the SampleBot (`--bot <SampleBot.exe>`,
    else beside the tool, else the newest `src/SampleBot/bin/*/net10.0-windows` above it) with the command as its D2_RUN (the
    words one a line, the options `--name=value`, the game's folder its first word) and waits for it, its output on the
    console and its exit code the command's; the SampleBot references D2Dotnet.Tools and runs the command in a GameSession
    round its bot, where the D2_* probes ran (the old probes at once, the scripts as the run). The tool sends nothing itself,
    so its `SampleBotCommand`s say `SendsInput` false and take no lock: the SampleBot takes its own single-instance lock and
    refuses beside another bot in its own words (the tool holding the lock would have made the child refuse). (2) The probes
    that send input but use the bot beyond the agent (its keys, panels, clicks, aim, screenshots) stay the SampleBot's own
    `HostedCommands` (moved verbatim out of GoalHost.Run.cs into `IGameCommand`s, their variables options): `run orifice`
    (D2_ORIFICE) and `re move [--tele]`, `re moves`, `re telerange [--pixels] [--directions]`, `re tp`, `re trapdoor`, `re
    enter <Area> [--step]`, `re hovercast` (the hover override's proof: kept, it holds the hover through the library's
    `HoveredUnitOverride`), `re recover`, `re press <hex,...>`, `re hire <n>`, `re emptycube`, `re potstat|potscan|potlists
    [--column] [--twice]`, `re states`, `re players`, `re inv [--tables]`, `re stashtabs`, `re bind`; D2Dotnet.Tools names
    them (`SampleBotCommands.Hosted`) so the tool lists and starts them, and a test holds the two lists together; stage 69
    deletes them with `Bot` ("the probes in Program.cs"). (3) `run chores` goes through the agent's town visit, which sees
    the healer first as `--town` does; D2_CHORES went to town and visited it without the healer. (4) `run visit` also takes
    someone (`run visit Akara`: to the NPC's town, then up to them where seen, else where the level places them; exit 1 when
    not in sight), which the plan's check asks for and D2_VISIT (an area) did not do. (5) An unknown D2_RUN now says so and
    exits 2 before the start's three seconds, listing every command. Tests: `GameCommandsTests` (the words and the `run`
    default; the runner's pick and its message; scripts are `IsRun`, probes not; `run travel`, `goto --via`, `home`,
    `chores`, `visit Akara` and a script's wrong words over the agent tests' rig; a missing argument shows the usage; the
    script the SampleBot is given and its round trip; a game command starts the SampleBot found, with the game's folder,
    beside a held lock and without taking it; no SampleBot found; the locator; the SampleBot's commands are exactly those the
    tool names; every command that plays the game is started by the tool, none of the tool's sends input; each moved
    variable is a command and no SampleBot source reads it; the six deleted probes are nowhere); `GameAgentTests` (the walk
    to a point, the retreat); `DiagnosticToolsTests`' count kept to stage 66's groups; `GenericHostTests` without
    `--walls`/`--ui-flags`; `NoSwallowedInterruptsTests` names HostedCommands.cs for `run orifice`'s NeedTown. The solution
    compiles; the new, architecture, host and NoRealInput tests pass. Built and unit-tested only, as this run asked.
    Deferred live check: with the bot stopped (or under `supervise.sh`'s hold), `d2dotnet run visit Akara` from another
    town or the field: the SampleBot starts (no second one beside a running bot: "Another SampleBot is running"), travels to
    the Rogue Encampment, walks up to Akara, prints "At ... from Akara." and exits 0, with screenshots under `--trail` (set
    by hand: the tool passes none) or the trail folder showing her beside Akara; `d2dotnet run goto ColdPlains:x,y --via
    ColdPlains`, `run home` (by portal, healed), `run chores` (healer, then the chores, the mercenary line), `run visit
    BlackMarsh` (the collision dump written, back to town), `run act 1` and `D2_RUN="act 1"` on the SampleBot directly (the
    same run, "D2_RUN ...: done" logged), `run orifice` in Act 2 with the staff; a few hosted `re` probes (`re move x,y`,
    `re tp`, `re potstat`, `re bind`) print as their variables did; the read-only `re` probes (`re walls` with its
    screenshot, `re ui-flags`, `re warps`, `re quests`, `re collision`, `re levels`, `re room`) run beside the playing bot
    without disturbing it (no hook line, her aim and play untouched in its log and screenshots) and exit 0; `d2dotnet help`
    lists the `run` and `re` commands; Ctrl+C in the tool stops the SampleBot it started and the tool exits with its code.

68. **Overlay.** `D2Dotnet.Overlay` with `LayeredOverlayWindow`, `OverlayRenderer` and the contributors
    (WorldMarkers, MovementTrace, ActQuests, EventFeed, CharacterPanel) on events and `IGameState`.
    *Verify:* live: the overlay follows the window and shows the panel, the route and the quests.
    *Done:* `src/D2Dotnet.Overlay` (net10.0-windows, WinForms, packable 0.1.0-preview with its public API tracked, in
    D2Dotnet.slnx). The SampleBot's Overlay.cs moved verbatim with its comments: `LayeredOverlayWindow` (the window,
    `Follow`, `Layer`, `Render` and their Win32), `OverlayRenderer` (the game's fonts and every `Draw*`, `Panel`, `Bar`,
    `Tree`), `OverlayText` (`Pretty`, `Words`, `Short`). Each frame (about 30 a second) `OverlayHost.Compose` makes an
    `OverlayScene` from the `IOverlayContributor`s (`Contribute(OverlayContext)`: the game state, the frame's time, the
    scene); the window draws it again only when `OverlayScene.SameAs` says it changed (the old lines, points and
    signature), or when it moved. The contributors, their code moved from the Funcs GoalHost.Run.cs gave the overlay:
    `CharacterPanel` (the quest from the new `ActivityStarted` event, which the goal runner publishes where it set
    `Overlay.Quest`; the step and why from `IActivityReporter`; life and mana; the typed `CharacterPanelModel` instead of
    the "stats|", "res|" and "skill|" pipe strings, read once a second and kept while she is not read), `WorldMarkers`
    (her halo and the monsters within 30, as `MonsterQueries.Enemies` picks them, ten times a second, none in town, the
    side panels' shift of her view), `MovementTrace` (the walk shown 3 s or while she walks, from the step nearest her;
    the teleports shown 3 s or while the walk goes where they end), `ActQuests` (the act's strip, once a second) and
    `EventFeed` (the five last events from `LogWritten`, the screenshots' lines left out); `Throttled<T>` is their shared
    "read at most once per interval". `AddOverlay()` registers them, the host and `OverlayImageStore` (the last frame,
    which the screenshots lay over the game's picture; was `Overlay.Frame()`). The SampleBot no longer uses WinForms.
    Departures, and why: (1) D2Dotnet.Overlay references Automation.Windows too: the projection of a world position to
    the screen is `GameWindow`'s (`GameWindowProjection` behind `IOverlayProjection`). (2) The overlay is not a hosted
    service of the host: as stage 65 found, the game's reader and window exist only once she is in a game, so
    `AddOverlay()` is called on the game's provider and GoalHost.Run.cs starts `OverlayHost` where it called
    `Overlay.Start`; the `EventFeed` is made early (where `Overlay.Add` was subscribed) and registered first, so the lines
    logged before the game are kept as before. (3) The contributors read the overlay's own `CachedGameState` over the
    reader, invalidated at each frame, not the bot's (cached by the bot's generation, it would hold still between her
    waits); each part is read once a frame where each Func read it again. (4) The paths come through `IRouteSource`
    (`BotRouteSource` over `Bot.Route`, `RouteAt`, `WalkingTo`, `TeleportRoute`, `TeleportRouteAt`) rather than events:
    they are state of the bot's walk and teleport planner, which go with `Bot` at stage 69. (5) A contributor that throws
    (a read while the game loads) leaves only its own part out of that frame; before, the Funcs after it were left out too.
    (6) The four recent log lines `Overlay.Add` kept (`Recent`, `LastLog`) are gone: nothing drew or read them (they only
    made a frame be drawn again, the same picture). (7) The last frame for screenshots is `BotDiagnostics.OverlayImages`
    (a static forwarder of the SampleBot's, until stage 69). Tests: `OverlayTests` (the events from the log, five kept, the
    screenshots' lines left out, the feed let go; the act's strip; the side panels' shift; her halo and the monsters
    within 30 placed, the freed barbarians and the dead left out, none in town, read ten times a second; the walk and
    teleport rules and their pixels; the panel's quest, step, why, vitals and facts; the character read once a second and
    kept; the typed model and the trees' names and colours; a frame drawn again only on a change; each frame reads afresh
    and a throwing contributor leaves only its part out; `Throttled`; `AddOverlay`'s five contributors and an early feed
    kept; no overlay left in the SampleBot), `OverlayStepTests` over `OverlayText`, `PackageTests` with D2Dotnet.Overlay.
    The solution compiles; the new, architecture, host, package and NoRealInput tests pass. Built and unit-tested only, as
    this run asked.
    Later (the item cards): what she has on her is one view, the same in a town and where she fights: `Possessions` makes an
    `ItemCard` of every item she wears, the mercenary wears and she carries (`Data.ItemDescriber`: every stat in the game's
    words, what the game folds into damage and defense worked out again by `ItemEnhancement`), the plain things counted.
    `ItemCards` writes them as lines that are broken, never cut (`CardWriter`), `CardPages` lays them in the columns
    `OverlayLayout.Columns` finds free at the sides, the middle kept clear, in pages that turn by themselves; a page is
    drawn once and copied each frame. A word on an item (why it is kept) comes from any registered `IItemNotes`. The skill
    card has each skill's level with what items add (`Data.SkillLevels`: the game keeps only the points with the skill).

    Deferred live check: under `supervise.sh` with `--trail`, the overlay appears over the game and follows it (moved,
    resized, minimized and restored: hidden while minimized; above the game only, under a window put over it; never
    focused, clicks pass through); the panel at the top left names the quest (the activity's title as each starts, "starting"
    before the first), the step in a player's words and the why, life and mana bars, level, class, area and act, gold,
    Str/Dex/Vit/Ene with what gear adds in green, any unspent points and the four resistances; the skill card at the top
    right with the trees' names; the act's quest strip along the top turning green as quests are done; the halo round her
    with what she does above her head, red rings on the monsters near her (none in town; in the right place with the
    inventory open); the gold rings of the walk and its X, the violet teleport lines; the last events at the bottom left
    (a kill, a pick-up, a potion) with their ages; the trail's screenshots show the overlay laid over the game's picture
    as before; and the Idle and Slow lines show no new stretch (the overlay's thread off the bot's flow).

69. **Cleanup.** Delete `Bot` and its forwarders, `QuestRunner`, the migration seams, `PLAN.md` and the probes in
    Program.cs. Switch `NoMutableStaticsTests` and `LayeringTests` to enforcing. Move the test project to net10.0
    (the automation tests no longer need SampleBot). Fill `PublicAPI.Shipped.txt` as 0.1.0-preview.
    *Verify:* SampleBot under 400 lines (394); CI green on Linux and Windows; a live Normal playthrough with its trail
    (deferred, below).
    *Done*, in two sittings of cleanup, then 27 steps. What each step moved, its departures and tests are in its own note
    below; this is where it ended.
    *What went.* `PLAN.md`, the probes (the `d2dotnet` tool's commands are the only diagnostics), the quest classes of the
    SampleBot (`IQuest`, Quests.cs, QuestsAct2-5) and the static forwarders (`LevellingGuide`, `ItemRules`, `RuneUpgrades`,
    `ClassCombat`, `Shop`, `StashPanel`, `InventoryPanel`); the 23 migration seams (`ILegacyActQuests` to `ILegacyWalk`, about
    230 members) with their namespace; `TownChores`; `ClickTargets`, `SkillBinder`, the static log and clock; and `Bot`.
    *Where it lives now* (D2Dotnet.Automation unless said):

    | Was | Is |
    |-----|----|
    | `Bot`, the hand-wired composition root | `AddD2Automation` (the DI extensions, partial files by area): every role a `TryAdd` singleton of the game's provider, the interfaces aliases of the one instance |
    | `Bot.Player()`, the heartbeat, the act's map and grid | `World.HeartbeatPlayer`, `Heartbeat` and its guards, `ActMapCache`, `WorldGrid`, `PlayerGrid`, `MonsterQueries`, `ThreatTracker`, `WaypointRegistry` |
    | `Bot`'s walks and travel | `Movement` (`WalkMobility`, `DefaultMovement`, `TeleportPlanner`), `Navigation` (`Walker`, `Traveler`, `LevelExplorer`, `WalkState`) |
    | `Bot`'s fights, the boss fights | `Combat` (`FightEngine`, `AreaClearer`, `BossFighter`, `SkillTableAttack`, `SkillMana`, `SkillKeyBinder`); an act's own in `Quests.ActN` |
    | `Bot`'s upkeep, retreat, death and corpse | `Survival` (`FieldUpkeep`, `MercenaryTender`, `BeltRefiller`, `FieldMode`, `Retreat`, `DeathRecovery`, `CorpseRecovery`, `CorpsePickup`) |
    | `Bot`'s inventory, pick-up, portals, new games | `Items.InventoryKeeper`, `Interaction.LootCollector`, `Town.TownPortalService`, `Session.GameSessionManager` |
    | `TownChores`, the town tasks | `Activities.TownTasks` over `Items.GearWearer` and `InventoryPacker`, `Town.GearShopper`, `BeltStocker`, `TownSeller`, `TownVisitEnds`, `TownHealer` and the services of stages 37 to 39 |
    | `QuestRunner` | `Goals.QuestRunner` (the run), `ActivityPreparation` (what comes before each try), over `Quests.QuestCatalog` and `Goals.CompleteDifficulty` |
    | `QuestEquipment`, the anvil, Khalim's Will | `Items.QuestWeapons`, `Items.EquipmentService` |
    | `CharacterBuild`, the point spending | `Build.CharacterBuild`, `Build.PointSpender` |
    | `ClickTargets`, the aim, `SkillBinder`, the screenshots, the hook's counts | D2Dotnet.Automation.Windows: `UnitClicks`, `GameWindowAim`, `SkillSelection`, `GameScreenshots`, `StallDiagnostics` |
    | `Bot.Log`/`Step`/`Why`, the trail, the panel's words, the watchers, `--record` | `Diagnostics`: `ActivityLog`, `ActivityReporter`, `ProofTrail`, `SpotDescriber`, `SceneDescriber`, the `GameWatcher`s, `Recording` |
    | GoalHost.Run.cs's start | `GameAttachment` (Windows), `Session.GameEntrance` |
    | The SampleBot | Program.cs, BotOptions.cs, GoalHost.cs, SampleBotServices.cs (section 9) |

    *The role interfaces added, and why.* Each stands where a layer would otherwise call up, or where two services of one
    layer need each other and a test must stand in for one. Read by the layers above and below alike: World's `IActMap`,
    `IPlayerGrid`, `IWalkState`, `IWalkableGround`, `ILevelPresets`, `IHurtCheck` (the monster queries ask the attack whether she
    can hurt one). Done by L3, asked by the steps: `Steps.Panels.INpcDialogOpener` (the NPC's menu needs her walked up to him).
    Done by the Windows project, asked by the OS-neutral library: `Steps.IScreenAim`, `IUnitClicks`, `ITargetObserver`,
    `ISkillSelection`, `IAimCalibration`, `IStallWatch`, `IGameEntryWindows`, `Diagnostics.IScreenshots`, `IScreenshotLayer` (the
    overlay's). Between the actions: `Movement.IStraightWalk`; `Navigation.ITraveler`, `IWalker`, `ILevelExplorer`,
    `IWaypointActivation`; `Combat.IMonsterFight`, `INearbyFight`, `IBossFight`; `Interaction.IObjectUse`, `IObjectReach`, `INpcTalk`,
    `INearbyLoot`, `IPickupReach`, `IQuestLoot`, `INearbyObjects`, `ICinematics`; `Survival.IFieldUpkeep`, `IBeltRefill`, `ICorpsePickup`,
    `IManaTopUp`, `IHopRest` (the walk asks for a rest, life and mana filled up where nothing is near, before a hop);
    `Items.ICarriedItems`, `IRoomMaker`, `ICursorClearer`, `IWeaponSwap`, `IRewardAnvil`, `ICountessTargets`;
    `Town.ITownHealer`, `ITownPortalHere`, `ITownVisits`, `ITransmuter`, `INpcMenu`, `IGoldRequests`, `IRepairBudget`,
    `IMercenaryKindCheck` (the town asks the farming for gold without knowing it); `Session.INewGames`; `Build.IPointSpender`;
    `Diagnostics.ISpotDescriber`, `Steps.Panels.IQuestLogProof`, `Quests.IQuestPanels`. In the activities and goals:
    `Activities.ILevellingQuests` (the levelling asks which quests are done, the quests' catalogue answers), `IVisitedTown`, and
    `Goals.IActivityPreparation`.
    *The rules, enforced.* `LayeringTests` with no exception; `NoMutableStaticsTests` over every assembly, with two
    exemptions, each with its reason in the test: a `[ThreadStatic]` field (one call's state on one thread, set and put back
    around it) and the constant arrays of the map generator's line-for-line port of libd2 (`D2Dotnet.Maps.Engine`). It checks
    the values too: a field declared as a read-only interface (`IReadOnlyDictionary`, `IReadOnlyList`, `IEnumerable`...) may
    not hold a plain dictionary, list, set or array (step 27). Every other static table is frozen, immutable or wrapped read only; `SavedCharacters.Folder` is read only.
    *The public API.* All of it is in `PublicAPI.Shipped.txt` as 0.1.0-preview: D2Dotnet.Automation 4468 entries, .Windows 162,
    the DI extensions 50, the Overlay 270; the `PublicAPI.Unshipped.txt` files are empty (a new public member goes there).
    Nothing has been published, so what 0.1.0-preview listed and no longer exists was taken out, not marked removed.
    *The tests* are split by what they need, not only by OS: D2Dotnet.Automation.Tests (net10.0, also the Linux CI job),
    D2Dotnet.Automation.Windows.Tests (net10.0-windows, without the SampleBot) and SampleBot.Tests (the SampleBot's own);
    section 3.1 says what each holds. `GoldenServices` builds the same provider for the last two, each with its own roles (the
    library's defaults, the SampleBot's choices).
    *Departures from the plan, and why.* (1) The roles are singletons of the game's provider, one a process, as `Bot` held
    them; only the class's profile is scoped to the game (section 7.3's scoping of the rest is a later behaviour change).
    (2) The `Add...<T>` helpers of sections 3.1 and 4 are not built: nothing needed them, and their shape is better chosen with
    the documentation's samples (stage 70). (3) Construction cycles are closed with `Lazy<T>` and `Func<T>`. (4) The watchers
    are no hosted services, and the game's provider is not the host's (section 9). (5) The goal is a difficulty at a time.
    (6) One switch was a `behaviour:` commit: the panel names the quests as the quest log does ("Den of Evil").
    Deferred live check: under `supervise.sh` with `--trail`, a Normal playthrough from a new character to Nightmare: every
    quest of each act (side quests included) done in the catalogue's order, town visits, deaths recovered, gold farming and
    the Countess runs; the panel speaking as before; the Idle and Slow lines with no new stretch over 200 ms against stage
    1's baseline; CI green on Linux and Windows. (The steps' own lines below name what to look at in it, part by part.)
    *The 27 steps* (each a sitting: the solution compiling, its tests green, built and unit-tested first, every
    step's live check deferred to one run at the end, as the user asked): 1. Foundations I (the log as a service,
    `Lazy<T>`, the act map and the grid, the key bindings; `Bot` gets the provider); 2. Foundations II (aiming,
    `ClickTargets` moved, panels closed, the game scope, skill mana and skill keys); 3. Foundations III (proof,
    screenshots, the trail, the heartbeat and the describers); 4. Foundations IV (the inventory and the belt: Items,
    Survival); 5. Foundations V (upkeep in the field and in town, the tables, the field mode); 6. retire
    `ILegacyNpcDialog`, `ILegacySession` and `ILegacyAttack`; 7. `ILegacySurvival`, `ILegacyDeath` and `ILegacyRetreat`;
    8. `ILegacyMovement`; 9. `ILegacyCombat` (with the World roles it needs); 10. `ILegacyFight` (the fight engine and its
    tactics registered); 11. `ILegacyWalk`; 12. `ILegacyNavigation`; 13. `ILegacyInteraction` and `ILegacyTownPortal`;
    14. `ILegacyTownServices` and `ILegacyMercenary`; 15. `ILegacyEquipment` and `ILegacyQuestSteps` (`QuestEquipment`
    moved); 16. `ILegacyActQuests`; 17. `ILegacyFarming` and `ILegacyLevelling` (`CharacterBuild` into Build);
    18. TownChores I (the town tasks into the library; the `Shop` and `StashPanel` forwarders gone); 19. TownChores II (the
    chores' own work moved; `ILegacyTown` retired); 20. `ILegacyGoalRunner` and `ILegacyAgent` (`QuestRunner` into the
    library; the Migration namespace gone); 21. `Bot` and the remaining statics deleted (the `GoalHost` composes the
    library); 22. the SampleBot down to its composition root; 23. stage 69 closed (layering without the seam exception,
    PublicAPI, the test projects, the docs); 24. every single-instance role registered by its interface, and a replaced role
    reaching every consumer; 25. the comments and this text that still told the old state as the present;
    26. the public API of the late `behaviour:` commits shipped, and this text true again; 27. the last two
    plain static dictionaries frozen, and `NoMutableStaticsTests` reading values too.
    *Conventions every step follows.* (a) A step moves a member verbatim, with its comments, into a public library type
    of the right layer, leaves a one-line forwarder on `Bot` only while a seam or a SampleBot file still calls it, and
    deletes the forwarder the moment its last caller moves. (b) From step 1 on, a role is registered in
    `AddD2Automation` (or, if Windows-only, in D2Dotnet.Automation.Windows' `AddWindowsGameInput`, made at step 2) as
    soon as it takes no seam and every dependency of it is registered; `Bot`'s lazy property then resolves it from the
    provider. A role still taking a seam stays hand-built by `Bot` and may take resolved services; a registered role
    never takes a hand-built one. Lifetimes stay what `Bot` gave them: singletons of the game's provider (one per
    process, as `Bot` was), not game-scoped (making them scoped is a later behaviour change, not part of this plan).
    (c) A construction cycle is closed with `Lazy<T>` (registered at step 1) or the existing `Func<T>` pattern
    (`DeathRecovery`'s `() => Session`), never by a new seam. (d) A seam's consumers switch to the library's concrete
    roles; a role interface is added only where a lower layer would call up (`LayeringTests`) or section 5 already
    names one. (e) `PublicAPI.Unshipped.txt` gains every new public member and loses each retired seam's entries.
    *Step 1, done.* D2Dotnet.Automation: `Diagnostics.ActivityLog` (`Bot.Log`'s body: the reporter's `Logged`, the
    `LogWritten` event, the console line `[HH:mm:ss] message` byte for byte, through an injected `TextWriter`) and
    `Diagnostics.ActivityLoggerProvider` (`BotLogger<T>.Log`'s rule: Information and up, an exception's message
    appended, written through the `ActivityLog`); `World.ActMapCache` (`Bot.Act` and `_act` verbatim, `KnownAct`, a
    `Generated` event, `Use` for an act generated elsewhere, and the level queries `PresetMonster`, `NpcPresets`,
    `PresetPositions`, `LevelPlaces`, `RouteLength`, `HasRouteToTown`); `World.WorldGrid` (`GridHere`, `KnownGrid`, the
    live collision read at most every 500 ms with each differing room logged once, `StallFlags`, `NearestWalkable`);
    `Steps.KeyBindingsCache` (`Keys`, `Refresh`). The DI extensions: an internal `LazyService<T>` registered as
    `Lazy<>`, the `ActivityLog` (the console's), `AddLogging` with the `ActivityLoggerProvider`, `ActMapCache`,
    `WorldGrid` and `KeyBindingsCache` (TryAdd; the ones over the game's reader by factory, so a provider without a game
    still builds). `Bot` takes the provider (its last constructor parameter; the `MapGenerator` parameter went), and
    `Act`, `GridHere`, `Keys`, `RefreshKeys`, `PresetMonster` and the quests' seam bodies forward to the resolved roles;
    `Bot.Log` (static, called from every town and quest file) forwards to `BotDiagnostics.Log`, the `ActivityLog`
    instance the `GoalHost` registers, so the provider's log and the static one are one. The composition subscribes
    `Bot.ActGenerated` (what the `Act` getter did on a generation: `Items.Difficulty`, `Items.IsRunewordBase`) to
    `ActMapCache.Generated`. The character selection's starter is the library's `GameEntry`, made in `GoalHost.Run.cs`,
    not a `Bot`. Departures, and why: the level she stands in (`Player().Area`, read through the heartbeat) and the act's
    town are the caller's, passed in, since L1 reads only the reader, data and maps (so `Act[Player().Area]` now reads
    the player before the map context: only the exception that stops a run outside a game can differ); `WorldGrid`'s
    time is the registered `TimeProvider` (the system's, as `DateTime.UtcNow` was) and its line goes through `ILogger`
    in the same words; the starter's failure screenshots are taken at once, named and logged as `Bot.Screenshot` named
    them (no play waits on them). Tests: `GoldenServices` builds each golden `TestBot`'s provider (`AddD2Automation`
    over the replayed reader, the recording input, the hidden window, the install's data and maps, the bot's log), and
    the act is set with `ActMapCache.Use` instead of reflecting into `_act`; `WorldMapTests` (an act generated only on a
    new act, seed or difficulty; one taken in not generated again; the live collision every 500 ms at most, each room
    logged once) and `FoundationServicesTests` (`Lazy<T>` resolves once; the log's line, event and time; the library's
    loggers from Information up).
    Deferred live check (step 1): the log lines and the overlay's last events as before (the console's
    `[HH:mm:ss] message` lines unchanged, the Idle and Slow tooling reading them); a new act or game generates its map
    once (no repeated generation stalls in the Idle and Slow lines); the "The game's collision differs from the map"
    lines as before, once a room; the character selection entered from a stopped run (the starter's `GameEntry`).
    *Step 2, done.* D2Dotnet.Automation: `Steps.IScreenAim` (`Aim`, `ToScreen`, `AimHeightFor`), `Steps.IUnitClicks`
    (`ClickAsync(UnitRef, onScreen)`, `InteractAsync(UnitRef, right, aim)`) and `Steps.ITargetObserver` (`Targeted`, what
    `RecordedGameInput` did for `--record`, which now implements it); `Steps.Panels.PanelCloser` (`Bot.ClosePanels`
    verbatim: up to three Escapes while a panel is open, 250 ms after each, the wait still named "ClosePanels"), registered
    in `AddD2Automation`; `Combat.SkillMana` (`CanCast` with the mobility mana reserve, `ManaCostOf`) and
    `Combat.SkillKeyBinder` (`BindAsync`, `KeyFailedAsync` with its 10 s throttle, and the `SkillKeysOnEntry` handler: it
    is itself the `IGameLifecycleHandler` of order 100). D2Dotnet.Automation.Windows: `GameWindowAim` (`Bot.Aim`'s
    halfway retry, `AimHeightFor` with `_aimHeights`, `_aimMisses` and `AimHeights`, `Calibrate`, and the seam's rule: the
    window's `AimHeight` when the targeter is the memory one, else the probe) and `UnitClicks` (`ClickTargets` verbatim,
    `Bot.NewScreenSearch` its own search, made only for a click asked for on the screen beside the hook);
    `AddWindowsGameInput` replaces `AddUnitTargeting` (its registrations, plus `UnitClicks` and `GameWindowAim`), and
    `GoalHost.Run.cs` calls it. The DI extensions: `CurrentGame` (`_gameScope`, `OpenGameScope` with its "Playing X as a
    Y" line, `GameScope`, `Profile` with the provider fallback, and `ProfileOf(player)` for the callers that pass her as
    they read her) and `GameScopeOnEntry` (order -100). `src/SampleBot/ClickTargets.cs` is deleted; `Bot.Clicks`,
    `Targeter` and `ScreenAim` resolve the registered `IUnitClicks`, `IUnitTargeter` and `GameWindowAim`, `PanelCloser`
    the registered one, and `Aim`, `AimHeightFor`, `Calibrate`, `ClosePanels`, `CanCast`, `ManaCostOf`,
    `BindSkillKeysAsync`, `SkillKeyFailedAsync`, `Profile`, `GameScope` and `OpenGameScope` forward. The log lines go
    through `ILogger` in the same words ("X is hovered N pixels above its feet.", "Screen mapping checked on ...", "Warning:
    the cursor hovered none of ...", "X's key did not select it: ... bound anew.", "Playing ... as a ..."; SYSLIB1012 is
    suppressed on the "Warning:" one to keep its words). Departures, and why: (1) `CurrentGame`, `SkillMana` and
    `SkillKeyBinder` are hand-built by `Bot`, not registered: they read her through the bot's heartbeat (`Player`), its
    mobilities and movement and its hotkeys, all still the bot's (convention (b)); their late-built inputs are `Func`s
    (convention (c)). (2) `SkillMana` takes whose profile to read as a `Func<MainPlayer, CharacterProfile>`
    (`CurrentGame.ProfileOf`), not `ICharacterProfileProvider`: `Bot.CanCast` read the game scope's profile first, which can
    differ from the provider's (a phase variant asked anew at each level), so the reads stay as they were; the roles
    already in the library still ask the provider. (3) `UnitClicks` takes the hover read as a `Func<HoveredUnit?>` (as
    `ScreenSearchTargeter` does), not the reader, so it is tested without a game. (4) The aim's rule checks the targeter's
    type rather than reading `Hover`, so the hover's writer is no longer made by an aim-height ask, only by the first hold
    or click (it writes nothing until then either way). (5) `SkillKeyBinder`'s throttle reads the `TimeProvider` (the
    system's in the bot, as `DateTime.UtcNow` was). (6) `AddUnitTargeting` (shipped in 0.1.0-preview) is marked removed in
    PublicAPI.Unshipped.txt. Tests: `GoldenServices` registers the bot's clock and generation, `BotStores.Clicks` and
    `AddWindowsGameInput` without a hook (her position read through the test's bot), as the GoalHost does;
    `AimHeightTests` asks `GameWindowAim`; `NoHookLeakTests` uses `AddWindowsGameInput` and checks that `GameWindowAim` and
    `UnitClicks` take no hook or writer; `UnitTargetingTests` checks that `UnitClicks` clicks through memory with the hook
    (no peek, the recording input told of the unit), searches the screen beside the hook only when asked (the corpse's
    fifth try) and without the hook always, refusing a click through memory there; `SkillKeyBinderTests` (the 10 s
    throttle and its line, the skills bound on entry, order 100). Seen: `DecisionGoldenTests.Teleport_decisions` fails now
    and then in a full SampleBot.Tests run (one Black Marsh line's next hop differs) and passes alone; it does so at step
    1's commit too (one of two full runs there), so it predates this step (an order-dependent grid, not looked into here).
    Deferred live check (step 2): NPCs, warps, doors, chests and her corpse are clicked through memory as before (no
    screen search with the hook in, except the corpse's fifth try: "Corpse: try 5, ..., searched for on the screen");
    `--record` still writes a "Target" entry before each click through memory; Calibrate's "Screen mapping checked on ..."
    line at the start; a new game rebinds her skill keys once ("bound anew" lines only on a key that selected nothing, at
    most every 10 s, as before); the "Playing ... as a ..." line at each game; the panels closed with Escape before a walk
    as before; no new Idle or Slow stretch.
    *Step 3, done.* D2Dotnet.Automation: `Diagnostics.IScreenshots` (`Folder`, `Screenshot`, `Save`, `KeepWithinBudget`,
    `Flush`) and `Diagnostics.IScreenshotLayer` (`ScreenshotLayer`: what is laid over a picture), which D2Dotnet.Overlay's
    `OverlayImageStore` implements (`AddOverlay` registers it as the layer); `Diagnostics.ProofTrail` (moved from the
    SampleBot, taking the screenshots and the `AreaArrivalGuard` rather than the bot; with it `Bot.Proof`, `Failure` and
    `TrailFolder` as `Proof`, `Failure` and `Folder`); `Diagnostics.SpotDescriber` (`Bot.Describe` verbatim, over the
    reader and the `ActMapCache`: the panel's "walking to Akara" word for word) and `Diagnostics.SceneDescriber`
    (`Bot.Surroundings` verbatim, over the reader and `MonsterQueries`); `Steps.Panels.QuestLogProof`
    (`Bot.ProofQuestLog`: the panels closed, the quest log key, 700 ms, the picture, the panels closed; a step, since
    Diagnostics may use only L1); `AreaArrivalGuard.NoteFirstMove` (`Bot.NoteFirstMove`, its line through an `ILogger` the
    new constructor takes). D2Dotnet.Automation.Windows: `GameScreenshots` (`Bot.Screenshot`, `Save` with its capture and
    saving locks, the detached save chain and the overlay's frame laid over, `ScreenshotFolder` as `FolderIn`,
    `ScreenshotBudget` as `DefaultBudget` (1 GB; `Budget` settable), `KeepWithinBudget`, `FlushScreenshots` as `Flush`;
    the capture a `Func<Screenshot>`, `Of(window, ...)` the game window's), `EndKey` (the `IStopKey` over
    `Interop.IsKeyDown(VkEnd)`) and `StallDiagnostics` (`Bot.StallInput` and `ILegacyMovement.WatchInput`'s snapshot of the
    hook's counts, `Watch()`); `AddWindowsGameInput` registers the three (`IStopKey` with TryAdd, the pictures in the
    `DataFolder`'s screenshots folder with the registered layer). The DI extensions: `BotHeartbeat`'s assembly in
    `AddD2Automation`, in its order: `CachedGameState` (`IGameState`), `StuckWatchdogOptions` (five minutes:
    `Bot.StuckLimit`), `DeathGuard`, `AreaArrivalGuard`, `StuckWatchdog`, `StopKeyGuard`, the `Heartbeat` (`IHeartbeat`)
    over the guards as one ordered list (End, death, arrival, stuck), its factory then making the `ProofTrail` and
    subscribing `CharacterStuck` to its `Failure` (when pictures are registered), and the `WaitHeartbeat`; with them
    `ProofTrail`, `QuestLogProof` and `SpotDescriber`. SampleBot: `BotHeartbeat` is the bot's view of the resolved
    instances (`Bot.Heart`, made on first use as before; `Bot.Player()` still invalidates the state and beats, on them);
    the GoalHost's own `IGameState`/`IHeartbeat` registrations went; `Bot` keeps forwarders (`Heart`, `Screenshot`,
    `Proof`, `Failure`, `ProofQuestLog`, `Describe`, `Surroundings`) and resolves `Screenshots`, `QuestLog`, `Stalls` and
    `Spots` (`Scenes` hand-built: `MonsterQueries` takes the combat seam); `TrailFolder`, `StartTrail`, `FlushScreenshots`,
    `KeepWithinBudget`, `ScreenshotBudget`, `ScreenshotFolder`, `Save`, `StallInput`, `NoteFirstMove` and `StuckLimit`
    were deleted, their callers on the library's members; `Timed` was unused and deleted. Every line goes through `ILogger`
    in the same words (numbers formatted as before, in the current culture). Departures, and why: (1) the heartbeat's
    events are the provider's `IAutomationEvents` rather than a bus of each bot's own: in the GoalHost that is the log's
    bus, where only `LogWritten` and `ActivityStarted` had subscribers (the overlay's), so nothing new reacts; the bots of
    the title screen and the character selection, whose events the own bus kept apart, are gone since step 1. (2) The
    golden providers register a bus of their own (no longer `BotDiagnostics.Events`), so the bots of parallel tests do not
    see each other's guards' events. (3) `GameScreenshots` has no constructor over the window (two public constructors
    with optional parameters break RS0026): `GameScreenshots.Of(window, folder, layer, logger)`. Tests: `ScreenshotTests`
    (the overlay's layer over a saved JPEG, none without one, a failed capture saving nothing, the folder kept within its
    budget the oldest first and the emptied trail folders deleted, the folder in the data folder; the trail: nothing
    before its start and a failure as a plain screenshot, the old runs pruned, the pictures numbered in order and named
    after the moment); `HeartbeatTests` (the heartbeat `AddD2Automation` registers: the guards' order and instances, the
    five minutes, End; the stuck stop logged with a picture; the first move in an area logged once);
    `PlayerHeartbeatGoldenTests` read the trail's folder through `Heart.Trail`; `GoldenServices` as above.
    Deferred live check (step 3): `--trail` writes a JPEG every 3 s and one at each key moment (an arrival's "arrived in
    X", a quest's, a boss's, a death's "died") into its run folder, with the overlay laid over each; trails older than two
    days are pruned at the start and the screenshots stay within 1 GB; `--quest-log` and a quest's done picture show the
    quest log; End stops her (at once, also in a long wait); a death, an arrival ("Moving (walking) N s after arriving in
    X" once an area) and a stuck stretch (logged with its picture) are seen as before; a stalled walk's line names the
    hook's counts and the window as before; the panel names where she walks as before ("walking to Akara", "a spot near
    the Waypoint", "on through the Black Marsh"); "Round her at her death" and "Big blow" lines as before.
    *Step 4, done.* D2Dotnet.Automation: `Items.InventoryKeeper` (`Bot.Loot`'s `ClearCursorAsync`, `SwapPlace`,
    `MakeRoomForAsync` with its cost table, `LowestDurability` and `HasItem`, and `Bot.Portals`' `KeysCarried` and
    `TownPortals`, verbatim: the same clicks, the 300 and 400 ms waits, the 2 s deadline, the same lines through `ILogger`)
    over the reader, the data, the input, the clock, the library's `InventoryPanel`, the panels' clicks, her (`Func`), the
    aim (`IScreenAim`), the pick-up (`Lazy<LootCollector>`, for `Ignore`: the pick-up makes room through the keeper) and
    the `SellPolicy`; `Survival.BeltRefiller` (the SampleBot's `InventoryPanel.RefillBeltAsync`, which still takes the
    panels' clicks to use, the town chores passing their own, and `Bot.Survival`'s `RefillBeltWhenQuietAsync` with
    `_lastRefill`: every 8 s at most, a row's room or no healing potion in the belt, no monster within 12 or 25) over the
    restock plan (`BeltLayout`, `Surplus`: what `Shop.BeltLayout` and `Shop.Surplus` forwarded to), `MonsterQueries` and
    the failure picture. SampleBot: the static `InventoryPanel` (TownChores.cs) is deleted, its callers (TownChores.cs,
    TownTasks.cs, Quests.cs, QuestEquipment.cs, `Bot.Quests`) on `Bot.InventoryUi`, the library's static `FreePlace` and
    `Bot.BeltRefiller`; `Bot.InventoryKeeper` and `Bot.BeltRefiller` are hand-built (convention (b): the pick-up, the sell
    policy, the restock plan and the monster queries are still the bot's); `ClearCursorAsync`, `MakeRoomForAsync`,
    `HasItem` and `LowestDurability` stay as forwarders (the seams and the town files call them), `SwapPlace`,
    `RefillBeltWhenQuietAsync`, `KeysCarried` and `TownPortals` went (the seams' bodies ask the keeper and the refiller).
    Departures, and why: (1) neither role is registered in `AddD2Automation`: each takes a role `Bot` still builds by hand
    (`LootCollector`, `SellPolicy`, `ProfileRestockPlan`, `MonsterQueries` take seams), so they are registered with those.
    (2) The deadlines and `_lastRefill` read the clock's time (the system's in the bot, as `DateTime.UtcNow` was). (3)
    `BeltRefiller` takes the failure picture as an `Action<string>` (`Bot.Failure`, as `GameUi` takes it), since the
    `ProofTrail` is made only when pictures are registered. (4) `RefillBeltWhenQuietAsync`'s summary said "every 20 s at
    most"; it says 8 s now, as the code does. Tests: `MakeRoomFor_decisions` asks `Bot.InventoryKeeper`,
    `SwapPlace_decisions` the keeper's public `SwapPlace` (no reflection), `Inventory_grid` the library's
    `InventoryPanel.FreePlace`, `Shop_belt_layout` the bot's `RestockPlan`; the four golden files unchanged. The
    PanelsTests line comparing the static forwarders with the library went with them.
    Deferred live check (step 4): a full inventory makes room as before ("Dropped X to make room for a WxH item.", the
    cheapest place first; quest items, treasures, tomes and the cube never dropped; kept items only for a quest item); a
    held item is put back ("Holding X: putting it back."), swapped in for one droppable item ("No room for X: swapped it in
    for Y.") or dropped; the belt refills on the way when quiet (no monster within 25, or 12 with no healing potion in the
    belt; at most every 8 s; "Moved N potions from the inventory to the belt.") and in town (the RefillBelt task and the
    potions' top-up), a column of a kind beyond the layout drunk as before; repairs, keys and town portal scrolls bought as
    before (the durability, the keys and the scrolls counted by the keeper).
    *Step 5, done.* D2Dotnet.Automation: `Survival.FieldUpkeep` (`Bot.Survival`'s `DrinkIfNeededAsync` with its `Where`
    labels, the repair, the mercenary and her potions; `TopUpManaAsync`; `LeaveBelowLife` and `LeaveBelow`) over the
    reporter, the repairs trip (`TownTripCheck`), `Survival.MercenaryTender` (`TendMercenary` and its five fields, the
    feeding pause of two minutes when his life reads stuck after a potion), the monster queries, the survival check, the
    potion drinker, the fight near her (`Func<AreaClearer>`: it reaches back through the fight) and the act's map;
    `Town.TownHealer` (`HealInTownAsync`, the healer `TownNpcs.Of(town).Healer`, talked to through the `NpcInteractor`);
    `Survival.CorpsePickup` (`PickUpCorpseAsync`: seven tries, the walk a few steps off, the plain step off, the click
    through memory and the screen search on the fifth try) over `Steps.ISkillSelection`; `Survival.SurvivalContextReader`
    (`ILegacySurvival.ReadSurvival`'s body; the seam forwards to it until step 7); `Survival.FieldMode` (`NoPotions`, set
    where `Bot.NoPotions` and `ILegacyFarming.FarmingMode` set it, and `Farming`, which the `FundsRequests` set as their own
    `Farming` changes, through their new `FieldMode` property); `RepairService.RepairsAffordable` (`Bot.RepairsAffordable`,
    the farming read on the `FieldMode`, its rule the static `Affordable`); `GameSessionManager.ExitAndRetryAsync`
    (`Bot.ExitAndRetryAsync`: the line, the picture, the panels closed, the new game, healed in town through
    `Lazy<TownHealer>`). D2Dotnet.Automation.Windows: `SkillSelection` (`SkillBinder`'s `Open` as `OpenRight`, `FindIcons`,
    which diffs two pictures of the window, and `MakeLeftAttack`), registered by `AddWindowsGameInput` as
    `ISkillSelection`, her read through the heartbeat as `Bot.Player()` reads her (the beat's player, the one its guards checked; review fix: it first returned the state's, read again after the beat). The DI extensions register `FieldMode`.
    The tables: `Bot.Tables.cs` is deleted. `NpcTowns` and `Healers` were forwarders to `TownNpcs` (the `NpcInteractor`
    reads `TownNpcs.NpcTown` since stage 9, the `TownHealer` `TownNpcs.Of`); `BossLairs` and `HitAndRun` are
    `RetreatOptions`' default `HitAndRunAreas` and `ActBosses` `ArrivalOptions`' default `AmbushBosses`, checked equal as
    sets before the switch (the old tables kept verbatim in `RetreatTests` and `TownPortalTests`), so the switch is no
    behaviour change; `Bot` passes the defaults only when no options are injected (the `GoalHost` injects the registered
    defaults), and the boss tactic takes a frozen copy of the retreat's hit-and-run levels; `DangerousCurses` was unused.
    `src/SampleBot/SkillBinder.cs` is deleted. `Bot` keeps forwarders for `DrinkIfNeededAsync`, `LeaveBelow`,
    `HealInTownAsync`, `PickUpCorpseAsync` and `NoPotions` (seams and the town and quest files call them); `TopUpManaAsync`,
    `ExitAndRetryAsync` and `RepairsAffordable` went, their seams' bodies on the library's members. Departures, and why: (1)
    `TendMercenary` with its fields is `FieldUpkeep`'s own part, `MercenaryTender`, so the mercenary's potions are tested
    without the survival check's and the repairs' dependencies; its times read the clock's time (the system's in the bot,
    as `DateTime.UtcNow` was), so the test moves time on; `TopUpManaAsync` keeps `DateTime.UtcNow`, as it compares with the
    drinker's times the survival check stamps with it. (2) `SkillSelection`'s 2 s deadlines read the clock's time too;
    `FindIcons` returns a read-only list. (3) None of the new Automation roles is registered but `FieldMode` and the
    Windows `SkillSelection`: each takes a role `Bot` still builds by hand (the `Walker` and `WalkMobility`, the
    `TownTripCheck`, the `NpcInteractor`, the `Retreat`, the `TownPortalService`, `MonsterQueries`, the restock plan), so they
    are registered with those (convention (b)); `TownHealer` stays hand-built until step 12, as planned. (4) The
    `GameSessionManager` takes the trail's picture as an `Action<string>` (`Bot.Proof`), since the `ProofTrail` is made only
    when pictures are registered. (5) `FundsRequests` takes the `FieldMode` as an init property, not a constructor
    parameter: its constructor shipped in 0.1.0-preview. Tests: `SurvivalSwitchGoldenTests` runs the check through
    `bot.Upkeep` (the `Survival.txt` golden unchanged); `MercenaryTenderTests` (a potion that does not raise his life pauses
    his potions for two minutes, and they come again after; one that does is followed by the next after 2.5 s; a reading
    never seen at half or more gets none); `TownServicesTests` (the repairs' affordability rule, and the `FieldMode`'s
    farming following the funds requests); `CorpseAndDeathTests` builds the `GameSessionManager` with its new parts;
    `TownNpcsTests` and `DistanceAndTownTests` compare with `TownNpcs`, the bot's forwarding tables gone.
    Deferred live check (step 5): potions drunk as before (the survival check's lines, "Mana N%: a mana potion ... for what
    comes" before Mephisto's moat and Diablo's seals); the mercenary fed below half his life ("The mercenary's life is N%:
    gave him a ..."), not her last two healing potions above a quarter, and the two-minute pause when his life reads stuck
    ("... still reads N% after a potion: no more potions for him for two minutes."); his death logged with its picture; the
    healer visited below 90% ("Talked to Akara: life N%, mana N%."); her corpse picked up after a death ("Corpse: try 1,
    ..."; Attack made the left skill first when it is not: "The left skill is X: N icons in its selection ..."; the fifth
    try "searched for on the screen"); a leave-and-retry ("... Leaving the game to try again.") heals in town in the new
    game; gold farming drinks and buys no potion, and after a failed repair no repairs trip until the round ends in town;
    the hit-and-run levels (portal first at Duriel, the Council, Mephisto, Diablo, Baal) and the ambush on the way back as
    before; no new Idle or Slow stretch.
    *Step 6, done.* `ILegacyNpcDialog`, `ILegacySession` and `ILegacyAttack` are retired: the three files, their
    PublicAPI.Unshipped entries and `Bot`'s explicit implementations are deleted. D2Dotnet.Automation:
    `Steps.Panels.INpcDialogOpener` (`OpenDialogAsync`, `CloseDialogAsync`), a role of L2 kept after stage 69 (the NPC menu
    may not call up into L3), which `Interaction.NpcInteractor` implements (its open through an explicit member, as its own
    `OpenDialogAsync` takes the speech's flag, passed as before: not given). `Steps.Panels.NpcDialog` takes the opener and
    `IScreenAim` (`Bot.Aim` forwarded to the `GameWindowAim`); `Session.GameSessionManager` takes the opener (the close
    before Save and Exit). `Combat.SkillTableAttack` takes `IScreenAim` (the aim and `AimHeightFor`), `IUnitTargeter` (the
    hover held for a burst: `Hold(new UnitRef(Monster, id, position))`, a helper `SkillTableAttack.Hold`), `SkillMana`
    (`ManaCostOf`) and `SkillKeyBinder` (`KeyFailedAsync`); `SorceressMeteorTactics` the aim and the key binder;
    `SkillCast` and `MeleeSwing` the aim, the targeter and the key binder; the same calls in the same order. `Bot.Hover`
    (the memory targeter's override) went with the seam, its last caller. Departures, and why: (1) the opener is taken as
    `Lazy<INpcDialogOpener>` by both: the `NpcInteractor` travels, the `Traveler`'s last leg (`NewGameLeg`) is the
    `GameSessionManager`, which closes a dialog through the opener (convention (c)); `Bot` passes `new Lazy<...>(() =>
    Npcs)`. (2) The `GameSessionManager` takes no `IScreenshots`: the seam's `Screenshot` was no longer called there (its
    pictures are the trail's, the `proof` it takes). (3) The hover held without the hook is the `ScreenSearchTargeter`'s
    `NothingHeld` rather than null: nothing held either way. (4) None of the roles is registered (convention (b)): the
    `NpcDialog`'s opener (the `NpcInteractor`, which takes `ILegacyMovement`, `ILegacyNavigation` and `ILegacyInteraction`)
    and its player (the bot's heartbeat read) are hand-built, `SkillCast` takes the `SkillKeyBinder` (hand-built: the game
    scope's profile and the bot's movement), `MeleeSwing` takes `ILegacyCombat`, the attack and the Meteor `ILegacyCombat`
    and `ILegacyFight`; each is registered with the last of those. Tests: the seams' fakes are fakes of the new
    collaborators, `FakeAim`, `FakeTargeter` and `KeyFailures` with the real `SkillKeyBinder` and `SkillMana` over no game
    (`AttackFakes.cs`, linked into SampleBot.Tests): `FightEngineTests`' attack, `NewRolesTests`' cast (a failed key is a
    bind and its line), `WindDruidProfileTests`' Hurricane; `FightTacticsGoldenTests`' traps cast through the bot's real
    `GameWindowAim`, targeter and key binder; `CorpseAndDeathTests`' new-game path through a `NoDialogs` opener;
    `PanelsIITests` checks the `NpcInteractor` is the opener and `Bot` no longer is. The solution compiles; the
    D2Dotnet.Automation.Tests (all), the SampleBot.Tests of the panels, combat, session, steps, golden and architecture
    areas and `NoRealInputTests` pass (`DecisionGoldenTests.Teleport_decisions` failed once in the batch and passes alone,
    as seen since step 1).
    Deferred live check (step 6): NPC menus open and close as before (Trade at Akara, Charsi and the other vendors, the
    heal at the healer, Cain's identify, Warriv's "Go East" by the keys and, failing them, the learned height's clicks: no
    new "Could not pick option" line); Save and Exit closes an open dialog first; the attacks aim and hold the hovered
    monster as before (casts go at the target by its id with the hook in, the bursts, the Meteor at a pack, a melee build's
    swings, the buffs, curses and summons through `SkillCast`); a skill key that selects nothing rebinds once ("X's key did
    not select it: ... bound anew.", at most every 10 s); the cheapest skill at a weak monster (Fire Bolt) as before; no new Idle or
    Slow stretch.
    *Step 7, done.* `ILegacySurvival`, `ILegacyDeath` and `ILegacyRetreat` are retired: the three files, their
    PublicAPI.Unshipped entries, `Bot`'s explicit implementations and `Bot.Surroundings` (the `SceneDescriber`'s forwarder,
    its last callers the seams) are deleted. `Survival.SurvivalCheck` takes the `SurvivalContextReader` (was `ReadSurvival`),
    her as the heartbeat reads her (`Func<MainPlayer>`, `Bot.Player`), `MonsterQueries` (`Enemies`), the `SceneDescriber`
    and the `ProofTrail` (a big blow's picture). `Survival.CorpseRecovery` takes the pickup (`Lazy<ICorpsePickup>`: the
    `CorpsePickup` takes the recovery) and the `ProofTrail` (a gear lost); `Survival.CorpsePickupHandler` the town through
    `Lazy<ITraveler>`; `Survival.DeathRecovery` her, the town (`Lazy<ITraveler>`), the healer (`Lazy<ITownHealer>`), the
    `SceneDescriber`, `IScreenshots` (a death's picture) and the `ProofTrail`; `Survival.Retreat` her, the portal home
    (`Lazy<ITownPortalTrips>`, the `TownPortalService`: it takes the retreat), the town, the way on foot and the walk
    (`Lazy<ITraveler>`) and the healer (`Lazy<ITownHealer>`, below 90%); the same calls in the same order.
    `VitalsHistory` is registered by `AddD2Automation` (`Bot.Vitals` resolves it). Departures, and why: (1) three small
    roles, against convention (d): `Navigation.ITraveler` (`Town`, `HasRouteToTown`, `TravelToAsync`; the `Traveler`
    implements it, its `HasRouteToTown` the act map's `HasRouteToTown(from, Town)` over the act the traveller reads, the
    bot's act map's), `Town.ITownHealer` (`HealInTownAsync`; the `TownHealer`) and `Survival.ICorpsePickup`
    (`PickUpCorpseAsync`; the `CorpsePickup`). The concrete roles take seams or hand-built roles (the `Traveler`
    `ILegacyMovement` and `ILegacyNavigation`, the `TownHealer` the `NpcInteractor`, the `CorpsePickup` the walker), so
    the death's, the corpse's and the retreat's tests could fake them only through those seams, which go at later steps;
    the roles keep the tests on what the survival asks and outlive the seams. (2) The route home is the traveller's, not
    the `ActMapCache`'s as planned: the `ActMapCache` reads the game's map context and the levels table, which the
    retreat's tests have not (they run without the game's files); the answer is the same act's. (3) The town is the
    traveller's (`Bot.Town` was), not a new `World` read. (4) Only `VitalsHistory` is registered (convention (b)): the
    `PotionDrinker` takes the hand-built `InventoryPanel` and `GameUi`, the `SurvivalCheck` the hand-built
    `SurvivalContextReader` (the retreat, the town portals, the monster queries over `ILegacyCombat`), the corpse's and
    the death's roles the hand-built pickup, traveller and healer, the `Retreat` the traveller and the portal service;
    each is registered with the last of those. Tests: `SessionFakes`' `RecordedDeath` is a fake of the new collaborators
    (`ICorpsePickup`, `ITownHealer`, `ITraveler`, `IScreenshots`, with a real `ProofTrail` over it: a failure is logged and
    pictured, so `CorpseAndDeathTests`' failure is its picture) and `FakeGame.Scenes()` the real `SceneDescriber` over the
    test game; `RetreatTests`' `Legacy` and `TownPortalTests`' `NoRetreat` fake the portal trips, the traveller and the
    healer; `FoundationServicesTests` checks `VitalsHistory` is one a provider. The solution compiles; the
    D2Dotnet.Automation.Tests (all), the SampleBot.Tests of the session, survival, town portal, death, corpse, retreat,
    architecture and golden areas and `NoRealInputTests` pass.
    Deferred live check (step 7): low life retreats as before ("... Leaving for town.", then "Back in town through a town
    portal." or, without one, "... Running back to town." on foot, then the healer); with no portal and no way on foot
    (Tal Rasha's tomb, the Arcane Sanctuary) out of the game; a second retreat from the same level within three minutes
    avoids it for ten ("X: retreating from it twice in a row; avoiding it for ten minutes."), never a town or a hit-and-run
    level, whose town visit is a quick one; a big blow logs its surroundings and its picture; the wait for mana with no
    monster near; a death recovered ("Died in X. Pressing Esc...", its picture and "Round her at her death: ...", the new
    game, the corpse picked up, "The corpse is picked up: all her gear is back (N items).", healed below 100%); her corpse
    in town picked up before leaving a game and after entering one; a corpse marked at the start brought back by a new
    game; no new Idle or Slow stretch.
    *Step 8, done.* `ILegacyMovement` is retired: the file, its PublicAPI.Unshipped entries, `Bot`'s implementation (in
    Bot.Teleport.cs), `Bot.SkillKeyFailedAsync`, `Bot.TeleportToAsync` and `Bot.TimedTeleportAsync` (left without a caller)
    are deleted, and the `TeleportOptions` parameter of `Bot`'s constructor with them (the planner is resolved). Its 22
    consumers take the library's roles: her through `World.HeartbeatPlayer` (new: `Bot.Player()`'s read moved verbatim,
    the state invalidated, a beat, the beat's player; `Bot.Player()` forwards to it), `CanCast` the `SkillMana`, the
    skill key's failure the `SkillKeyBinder` (`KeyFailedAsync`), `Aim` and `ToScreen` the `IScreenAim`, the first move
    the `AreaArrivalGuard`, the drink the `FieldUpkeep`, `Enemies` the `MonsterQueries`, the hit while walking and the
    walk the `Walker` (the walk mobility through `Lazy<Walker>`), the stall's input watch the `StallDiagnostics` behind
    the Steps' new `IStallWatch`, `ClosePanels` the `PanelCloser`; the same calls in the same order. Registered by
    `AddD2Automation`: the `HeartbeatPlayer`, `IPlayerGrid` and the `TeleportPlanner` (`Bot.TeleportPaths` resolves it);
    by `AddWindowsGameInput`: `IStallWatch` and `IClientArea` (the `GameWindow`). Departures, and why: (1) two small roles,
    against convention (d), as at step 7: `World.IPlayerGrid` (`GridHere`, `StallFlags`; the `PlayerGrid` over the
    `WorldGrid` and the `HeartbeatPlayer`), because the `WorldGrid` needs the game's levels table and map generator, which
    the movement's, the navigation's and the interaction's tests have not; and `Survival.IFieldUpkeep`
    (`DrinkIfNeededAsync`; the `FieldUpkeep`), because the `FieldUpkeep`'s graph (the potions, the retreat, the town trips)
    is far beyond what a walk's test should build. (2) The mobilities and `DefaultMovement` are not registered, against the
    plan: they take hand-built roles (the `SkillMana` and the `SkillKeyBinder` over the bot's mobilities and keys, the
    `FieldUpkeep`, the `MonsterQueries` over `ILegacyCombat`, the `Walker` over `ILegacyWalk`), and convention (b) keeps a
    registered role from taking a hand-built one; `Bot` builds them as before, the list in its order (Teleporting,
    BladeWarping, Leaping, Walking). They are registered with the last of those seams. (3) The walk mobility takes the
    upkeep through `Lazy<IFieldUpkeep>` as well as the walker through `Lazy<Walker>`: the upkeep's town trips take the town
    portal, which takes the movement, which takes the walk mobility (convention (c)). Tests: `MovementTests`' `Legacy`
    became the shared `Movement/MoveWorld` (the library's `HeartbeatPlayer`, `SkillMana` over a few skills' costs,
    `SkillKeyBinder`, `AreaArrivalGuard`, `MonsterQueries` and `PanelCloser` over the test's her, with fakes of the aim, the
    grid, the upkeep and the stall watch noting their calls), `InteractionTests`' `Standing` is a `MoveWorld` with her mode
    set, and the navigation's, the doors' and the fight's tests build their roles over it; a key's failure is the
    binder's bind and a hit on the way the walker's; `DecisionGoldenTests.Teleport_decisions` resolves the
    `TeleportPlanner` from the bot's provider (`TestBot.Services`). The solution compiles; the D2Dotnet.Automation.Tests
    (all), the SampleBot.Tests (all but the repository-root ones outside the repository, which pass built inside it, and a
    heartbeat timing test that passes alone), the architecture and golden tests and `NoRealInputTests` pass.
    Deferred live check (step 8): walking and teleporting as before (a Sorceress: "Moving (teleporting) ..." and
    "Moving (walking) ..." once after each arrival, the hops at a target, the walk's steps), leaping (a Barbarian) and
    blade-warping (an Assassin with the skill) where the class has them; a skill key that selects nothing rebinds; a
    stall logged with its flags and the input watched; the drink on the walk; a hit on the way noted; no new Idle or Slow
    stretch on the walks.
    *Step 9, done.* `ILegacyCombat` is retired: the file, its PublicAPI.Unshipped entries and `Bot`'s implementation (in
    Bot.Combat.cs) are deleted. The two L1 reads take L1 roles, the only way they know about the fight and the walk:
    `World.MonsterQueries` the act's difficulty through `World.IActMap` (`Act`, `KnownAct`; the `ActMapCache` implements
    it, registered as one) and the class's attack through `World.IHurtCheck` (`CanHurt`; the `SkillTableAttack` implements
    it), taken as `Lazy<IHurtCheck>` (the attack takes the monster reads); `World.ThreatTracker` her through the
    `HeartbeatPlayer`, the grid last made through `IPlayerGrid.KnownGrid` (new; the `PlayerGrid`'s is the `WorldGrid`'s), and
    the travel flag and the walk under way through `World.IWalkState` (`Travelling`, `Retreating`, `CurrentWalk`),
    which `Navigation.WalkState` implements over the `Traveler`, the `Retreat` and the `Walker` (each through `Lazy`). The
    fight's range is one constant, `ThreatTracker.FightRange` (18; `Bot.FightRange` refers to it). The combat's consumers
    (`AreaClearer`, `BossFighter` and its two tactics, `FightEngine`, `HazardService`, `ProfileBuffs`, `ProfileSummons`,
    `MeleeSwing`, `RangedPositioning`, `SkillTableAttack`, `SorceressMeteorTactics`, `Approach`, `BossKite`,
    `CasterMeleeGiveUp`, `CurseEvasion`, `Kite`, `MoveIntoReach`, `SummonerPriority`, `WeaponSwapCast`) and
    `Navigation.BuffInterjection` take her (`HeartbeatPlayer`), the act (`IActMap`), the grid (`IPlayerGrid`), the walk's
    state (`IWalkState`) and the fight of one monster (`Combat.IMonsterFight`, the `FightEngine`): the same calls in the
    same order. `CurseMarks` and `TargetBlacklist` are registered by `AddD2Automation` (over the game clock, as `Bot` made
    them) and `Bot` resolves them. Departures, and why: (1) the act is asked through `IActMap`, not the `ActMapCache`
    itself, and the fight of one monster through `IMonsterFight`, not the `FightEngine`, against convention (d), as
    `IPlayerGrid` at step 8: the `ActMapCache` reads the game's map context and levels table, which the combat's and the
    fight's tests have not (they set an act by hand), and the clear's and the boss fight's tests note or fake each fight
    rather than run the engine and its tactics. (2) The constant lives on `ThreatTracker` (L1), not on `AreaClearer` or a
    `CombatOptions` record: the threats on the way ask it and may not use L3. (3) The `WalkState`'s getter for the walk
    reads the `Walker`'s `Current` as `Bot` did; nothing reads `Retreating` from it but the clear. (4) Only `CurseMarks`
    and `TargetBlacklist` are registered (convention (b)): the `MonsterQueries` takes the attack (hand-built, over
    `ILegacyFight`), the `ThreatTracker` the monster reads and the `WalkState` (over the hand-built traveller, retreat and
    walker), the `HazardService` the movement (hand-built), the `RangedPositioning` the hazards, the `AreaClearer` the
    fight engine (over `ILegacyFight`); each is registered with the last of those (step 10 for the engine and the attack).
    Tests: `CombatTests`' and `FightEngineTests`' `Legacy` became `Roles` (fakes of `IPlayerGrid`, `IWalkState`, `IActMap`,
    `IHurtCheck` and `IMonsterFight`, her read through the library's `HeartbeatPlayer` over `FakeGame.Heart`); the
    monster reads with no act or attack are `FakeGame.NoCombatQueries` (the movement's, the session's and the
    mercenary's tests); `FightTacticsGoldenTests` builds the tactics over the bot's `PlayerRead`, `PlayerGrid` and
    `ActMap`; `FoundationServicesTests` checks `CurseMarks` and `TargetBlacklist` are one a provider.
    Deferred live check (step 9): fights choose and give up targets as before (an immune monster skipped, a hopeless one
    given up on and left alone after three unhurt tries, summoners first, a plain monster fought 12 s and a boss or
    summoner 30 s, the Meteor at a pack); the oncoming-threat check while walking (a monster coming at her along the way
    stops the step and is fought; while travelling only those worth their experience); ground fire and lightning
    dodged; the curse evasion and the kite reading the act's levels; the boss fights (the portal first in an act boss's
    level); no new Idle or Slow stretch.
    *Step 10, done.* `ILegacyFight` is retired: the file, its PublicAPI.Unshipped entries and `Bot`'s implementation (in
    Bot.Combat.cs) are deleted. Its consumers take what it forwarded to, the same calls in the same order: the casts' mana
    is the `SkillMana`'s `CanCast` (`CorpseExplosionFollowUp`, `FightBuffs`, `ProfileBuffs`, `ProfileSummons`,
    `SorceressMeteorTactics`, `LayTraps`; `SkillTableAttack`, which took the `SkillMana` already, asks it for both); the
    walk straight at a spot (`Approach`, `AvoidRetaliation`, `ClearLine`, `NoDamageReposition`) is `Movement.IStraightWalk`
    (new; `WalkMobility` implements it, `Bot.Walking` is given); the pictures are the `ProofTrail`'s `Proof` (`FightEngine`,
    `DiabloBeamDodge`, both boss tactics) and the `IScreenshots`' `Screenshot` (the engine's give-up); the survival check is
    `Survival.IFieldUpkeep` through `Lazy` (`FightEngine`, `SkillTableAttack`: its trips to town fight their way there); the
    mercenary's kind `Town.IMercenaryKindCheck` (new; the `MercenaryService` implements it) through `Lazy`; the closing
    line's skill the attack's `Selected` (the engine takes the `IAttackStrategy`). `AddD2Automation` registers
    `FlinchWatch`, `MonsterMotionTracker` (the attack's and its Meteor's one tracker) and `WeaponSkills` (over the reader's
    equipped items), over the clock, and `Bot` resolves them. Departures, and why: (1) two small roles, `IStraightWalk` and
    `IMercenaryKindCheck`, rather than the concrete `WalkMobility` and `MercenaryService` (convention (d)), as `ITraveler`
    and `ITownHealer` at step 7: the fight's tests and the golden replay of the tactics (FightTacticsSplit.txt's 29
    "walk to" lines) note the walk rather than press keys, and the `MercenaryService` takes `ILegacyMercenary` until step
    14. (2) The fight is not registered yet (the plan's step named `SkillCast`, `WeaponSwapCast`, the meteors, the corpse
    explosions, the fight buffs, the attack's chain, the `SkillTableAttack`, the buffs, the summons, the `FightEngine` and
    the `BossFighter`): each takes, directly or through one it takes, a role still hand-built by `Bot` (convention (b)):
    the `SkillKeyBinder` and the `SkillMana` take the movement (`DefaultMovement` over the mobilities, whose
    `WalkMobility` and teleports take the `Walker`, over `ILegacyWalk` until step 11), the `SkillCaster`'s and
    `SkillHotkeys`' bot reads, the monster reads (over the attack), the `HazardService` (the movement), the `DoorService`
    (`ILegacyNavigation`), the `FieldUpkeep` (the town trips), the boss fight the `Walker` and the `TownPortalService`
    (`ILegacyTownPortal`). They stay hand-built in Bot.Combat.cs, the tactic list and the boss tactics in their order
    with their `ForCombatKinds` wrappers as they were, and `Bot.PackOpener` keeps its rule (the meteors only once the
    attack was made); each is registered with the last of its roles (the movement at step 11 or 12). Registering them then
    as one factory each for the tactic list and the boss tactics, in Bot.Combat.cs's order, holds. Tests: `FightEngineTests`'
    `FakeFight` fakes `IStraightWalk`, `IFieldUpkeep`, `IMercenaryKindCheck` and `IScreenshots`, its pictures through a real
    `ProofTrail` (the key moments kept off its events), the attack a `KeptAttack` with Fire Bolt selected; the casts' mana is
    the real `SkillMana` (`AttackRoles.Mana`: over the game's skills when the test has them, with the mana for them, else a
    game whose skills table is empty, so every skill she has is free, as the fakes' `CanCast` had it);
    `WindDruidProfileTests`' `Mana` is `AttackRoles.Mana()`; `FightTacticsGoldenTests`' `Kept` fakes the same roles over
    the replayed bot, its mana the bot's `SkillMana` (FightTactics.txt and FightTacticsSplit.txt unchanged);
    `FoundationServicesTests` checks `FlinchWatch`, `MonsterMotionTracker` and `WeaponSkills` are one a provider.
    Deferred live check (step 10): a boss fight (Blood Raven, then Andariel) under `supervise.sh` with `--trail`: the buffs
    and summons before the boss, the fight's pictures ("fighting Blood Raven" every 5 s, "Blood Raven killed") and the
    closing line naming the skill used ("with FireBall"), the survival check drinking in the fight, the mercenary's kind
    checked; the Sorceress's Meteor on a pack where a hop lands; a fight given up pictured ("gave up on ..."); the walks of
    the approach and the steps off a lightning thrower; the screenshots of the fight and the kill; no new Idle or Slow
    stretch.
    *Step 11, done.* `ILegacyWalk` is retired: the file, its PublicAPI.Unshipped entries and `Bot`'s implementation
    (Bot.Walker.cs) are deleted, with `Bot`'s forwarders only it called (`Describe`, `OncomingRange`, `Oncoming`, `GivenUp`,
    `Hopeless`, `MonsterToFight`, `GivesExperience`, `TeleportTravel`, `FightRange`). Its consumers take what it forwarded
    to, the same calls in the same order: the `Walker` takes a `WalkerRoles` (the spot's name, the cursor, the
    `LevelExplorer` through `Lazy` for the spots passed, the `IWalkState` for the travel flag, the movement through `Lazy`,
    the `TargetBlacklist`, the `ThreatTracker` for what ends a step early, the fight on the way and the Meteor through
    `Lazy`); `TeleportTravel` moved onto the `Walker` verbatim with its comments (not retreating, the walk state's, and the
    movement's `Can(Blink)`), and the oncoming errand asks it of the context's walker; `OncomingThreatInterjection` takes
    the `ThreatTracker`, the `MonsterQueries`, the `TargetBlacklist`, the `IWalkState` and the fight (`Lazy`), with
    `ThreatTracker`'s two range constants; `LootInterjection` the pick-up (`Lazy`), `ShrineAndChestInterjection` the chests
    and shrines (`Lazy`), `BeltRefillInterjection` the belt; `LevelExplorer` the fight (`Lazy`) and `ThreatTracker.FightRange`;
    `HiddenWallStuckHandler` and `GiveUpStuckHandler` the `IScreenshots`. `Bot.Walker` builds the five interjections in their
    order (the oncoming threat, the buffs, the pick-up, the chests and shrines, the belt) and the stuck chain keeps its five
    handlers in Bot.Navigation.cs's order. Departures, and why: (1) six small roles rather than the concrete classes
    (convention (d)), as `IStraightWalk` at step 10: `Diagnostics.ISpotDescriber` (the `SpotDescriber`),
    `Items.ICursorClearer` (the `InventoryKeeper`), `Combat.INearbyFight` (the `AreaClearer`), `Interaction.INearbyLoot`
    (the `LootCollector`, its default range, as the seam asked), `Interaction.INearbyObjects` (the `ShrineUser`) and
    `Survival.IBeltRefill` (the `BeltRefiller`): the walk's tests note each errand rather than run the fight, the pick-up
    or the act's map, as the seam's fakes did. (2) The walker's roles are one parameter object, `WalkerRoles`, rather than
    nine more constructor parameters (the walker takes fourteen besides). (3) The cycle edges (the explorer, the movement, the
    fight, the Meteor, the pick-up, the chests and shrines) are `Lazy`; the Meteor's is `Bot.PackOpener` resolved once,
    which is the attack's `SorceressMeteorTactics` made with it (its `NoPackOpener` branch never ran: the attack is made
    first). (4) Nothing is registered yet (convention (b)): the `Walker` takes the `DoorService` and the `LevelExplorer`
    the seam `ILegacyNavigation` (step 12), the oncoming errand the `ThreatTracker` over the hand-built `WalkState`, the
    pick-up and the chests the `LootCollector` and `ShrineUser` over `ILegacyNavigation`; the walker, its interjections,
    the `DoorService` and the stuck chain are registered with step 12, in these orders, and with them the movement (its
    `WalkMobility` takes the walker) and so the fight that step 10 left hand-built. Tests: the seam's fakes (WalkerTests'
    `Walk`, the `WalkSeam`s of InteractionTests, StuckDoorsWarpsTests and TravelerTests, MovementTests' proxy) became one
    `WalkErrands` (Navigation/WalkErrands.cs) faking the six roles, `IScreenshots`, `IWalkState` and `IPackOpener`, each
    call noted as before, over the library's own `TargetBlacklist`, `ThreatTracker` and `LevelExplorer`; the threats read
    every monster as immune (what ends a step early never there, as the fakes' `MonsterToFight` was false), and the oncoming
    errand's test puts the world's Zombie on her way ahead (`MoveWorld.Enemy`) instead of the fake's list, its monster reads
    hurting all (`MoveWorld.Queries`). `DecisionGoldenTests.Teleport_decisions` fails in the full golden run (the Golden,
    Architecture and World filters together) and passes alone and with its class, before this step as after (checked on
    the step's base commit): it asks the `TeleportPlanner` and the grid, which this step does not touch.
    Deferred live check (step 11): under `supervise.sh` with `--trail`, walks through a level with the oncoming fights (a
    pack coming at her along the way fought first, "N coming at her along the way ahead"), the loot picked up, shrines and
    chests used on the way and the belt refilled when quiet; by teleport, nothing fought on the way but a pack where a hop
    lands (the Meteor first), the shrines alone taken; a level explored with the rooms passed counted; a stuck walk opens a
    door, teleports over a hidden wall, waits out the mercenary, sidesteps or gives up with its "stuck" screenshot as
    before; the panel names the walk's target as before ("walking to Akara", "the way into the Tower Cellar"); no new Idle
    or Slow stretch.
    *Step 12, done.* `ILegacyNavigation` is retired: the file, its PublicAPI.Unshipped entries and `Bot`'s implementation
    (Bot.Navigation.cs) are deleted, with `Bot.ClearAroundAsync` (Bot.Travel.cs), whose one caller it was. Its consumers
    (`LootCollector`, `NpcInteractor`, `ObjectInteractor`, `ShrineUser`, `DoorService`, `LevelExplorer`, `SeamCrosser`,
    `Traveler`, the legs `CrossActLeg`, `ArcaneSanctuaryLeg`, `TownPortalHomeLeg`, `RouteLeg` and `RedPortalLeg`,
    `WarpTraveler` with `LeverWarpObstacle` and `CoverWarpObstacle`, `WaypointTraveler` and `TownTripCheck`) take what it
    forwarded to, the same calls in the same order: the act's map `World.IActMap` (the `ActMapCache`), the retreat
    `World.IWalkState` (the `WalkState`), the object click the `ObjectInteractor` through `Lazy`, the click on a unit and the
    hooked click `Steps.IUnitClicks` (`ClickAsync` and `InteractAsync`, with the `UnitRef` the bot made of the seam's
    arguments), the potion and fight before each attempt at a warp `Navigation.AroundClearer` (Bot.Travel.cs's
    `ClearAroundAsync` moved verbatim with its comment: nothing on a retreat, the drink, a fight within 10 when a monster
    is within 8), the dialog closed after a waypoint that did not take her `INpcDialogOpener` (the `NpcInteractor`) through
    `Lazy`, the failure the `ProofTrail`'s `Failure`, the mercenary's kind `Town.IMercenaryKindCheck` (the
    `MercenaryService`) through `Lazy` and the repairs trip the `TownTripCheck` through `Lazy`. `AddD2Automation`
    registers `NavigationMemory` (one a process), `AreaTransitionWaiter`, `WaypointRegistry` (over the registered
    `IWaypointStore`, which the GoalHost registers as `BotStores.Waypoints`, and her as the `HeartbeatPlayer` reads her)
    and `Cinematics`, and `Bot` resolves them. Departures, and why: (1) the act's map is asked through `IActMap`, not the
    `ActMapCache` itself, as at step 9: the navigation's and interaction's tests set an act by hand, without the game's
    map context and levels table the `ActMapCache` generates from. (2) The object click is a small role,
    `Interaction.IObjectUse` (`UseObjectAsync`; the `ObjectInteractor` implements it), taken as `Lazy<IObjectUse>`, rather
    than `Lazy<ObjectInteractor>` (convention (d)), as `INearbyLoot` at step 11: the doors', levers', covers', waypoints'
    and portals' tests note the click and answer it ("use X"), as the seam's fake did, rather than walk up to the object.
    (3) `ClearAroundAsync` is a Navigation helper of its own, `AroundClearer`, which the `WarpTraveler` takes, not a
    member of the `Traveler`: the `Traveler`'s `RouteLeg` takes the `WarpTraveler`, so the warps asking the traveller would
    be a cycle; its upkeep and fight are taken through `Lazy`, as the walk takes them. (4) Only the four roles above are
    registered, against the plan's list (convention (b)): the `WaypointTraveler`, the `Traveler` and its legs, the
    `WarpTraveler` and its obstacles, the `SeamCrosser`, the `LevelExplorer`, the `DoorService` and the `ObjectInteractor`
    take the `Walker`, which stays hand-built (its pick-up, its chests and shrines and its explorer's town trips take
    `ILegacyInteraction` until step 13, its movement and fight the `TownPortalService` over `ILegacyTownPortal`); the
    `NpcInteractor` takes `ILegacyInteraction`, and the `TownHealer` the `NpcInteractor`. They stay hand-built in
    Bot.Navigation.cs and Bot.Interaction.cs, the eleven legs and the four obstacles as explicit lists in their order (the
    leg list as before: the other act, the Arcane Sanctuary, the waypoint passed, a portal home, the portal back, a waypoint
    on the way, the route, the red portal, a portal home with no route, the waypoint home, the new game, whose
    `NewGameLeg` takes the process's `NewGameFallbackBudget`, the GoalHost's registered singleton; the obstacles: the
    lever, the cover, standing on the warp, a portal over it), and are registered with step 13 or 14. Tests:
    `NavigationFakes`' `FakeNavigation` fakes the new roles (`IActMap`, `IWalkState`, `IObjectUse`, `IUnitClicks`,
    `INpcDialogOpener`, `IMercenaryKindCheck`) and is the pictures of a real `ProofTrail` (`Proof`), so a failure is noted
    "failure: ..." as before; `Objects` and `Dialogs` hand it out late; `TravelerTests`' and `StuckDoorsWarpsTests`'
    fixtures build the legs, the warps (over an `AroundClearer` of the movement's upkeep and the errands' fight), the
    obstacles, the doors and the explorer on the new collaborators; `WalkErrands.Explorer` builds the walk's explorer over
    throwing fakes of the act, the mercenary and the repairs trip (as the seam's proxy did); `InteractionTests`,
    `FightEngineTests` and `WalkerTests` likewise; `FoundationServicesTests` checks `NavigationMemory` and
    `AreaTransitionWaiter` are one a provider. The solution compiles; the D2Dotnet.Automation.Tests (all) and the
    SampleBot.Tests (all, built inside the repository, the architecture and golden tests and `NoRealInputTests` among them)
    pass, but for `DecisionGoldenTests.Teleport_decisions`, which failed in the full run and once with its class and passes
    alone and with its class on a second run, as seen since step 1 (it asks the `TeleportPlanner` and the grid, which this
    step does not touch).
    Deferred live check (step 12): under `supervise.sh` with `--trail`, travel across acts by waypoint (another act's town
    through the town's waypoint, a waypoint on the way taken and one passed activated, "Could not activate the X waypoint."
    never for one in sight), through warps (stairs, ladders, cave mouths: "Entering X (the warp at ...)", a potion and the
    fight round her before each attempt, the hooked clicks aimed elsewhere after one that took her nowhere) and seams, into
    the Arcane Sanctuary by its portal and back through the red portals (Tristram, the Cow Level's way back); home by a town
    portal from more than a level away and by the waypoint; doors opened on the way and the Kurast Sewers' lever and the
    trap doors over warps (the Ancient Tunnels', the Lost City's) used; the mercenary's kind checked and the repairs trip
    while exploring a level; NPC dialogs opened and closed (a waypoint that did not take her closes the dialog); a failure
    pictured in the trail; no new Idle or Slow stretch on warp, object or NPC clicks.
    *Step 13, done.* `ILegacyInteraction` and `ILegacyTownPortal` are retired: the files, their PublicAPI.Unshipped entries and
    `Bot`'s implementations (Bot.Interaction.cs's and Bot.Portals.cs's) are deleted, with `Bot`'s forwarders only they called
    (`Shop.BeltLayout`, `IsImmune`, `GroundFire`, `InFire`, `MissileHalfWidth`, `DrinkIfNeededAsync`). Their consumers take what
    they forwarded to, the same calls in the same order: the `DefaultPickupPolicy` the `IItemEvaluator` (the `GearEvaluator`'s
    `IsWorthPickingUp` and `SlotOf`), `KeepPolicy.IsLooseScroll` with a full tome, the `IRestockPlan`'s `BeltLayout` and the
    `FieldMode`; the `LootCollector` the `MonsterQueries`' `IsImmune` and the room made by the `InventoryKeeper`; the
    `NpcInteractor` the `ProofTrail`'s `Proof`; the `TownTripCheck` the `FieldMode`, the town visit (`Town.ITownVisits`,
    `VisitAsync(TownVisitProfile.Selling)`) and the `RepairService`; the `TownPortalService` a `TownPortalRoles` (her as the
    heartbeat reads her, the act's map for the town and the routes, the object click, `IUnitClicks`, the `FieldUpkeep`, the
    `InventoryKeeper`'s cursor, the `PanelCloser`, the `MonsterQueries`, the `AreaClearer`, the `IPlayerGrid`, the
    `HazardService` with its `InFire`, `RangedPositioning.MissileHalfWidth`, the `TeleportMobility`, `IScreenAim` and the
    `ProofTrail`). `ITownVisits` is implemented by the SampleBot's `TownTasks` (through a new `GameUi`, as the bot's selling
    visit made it) and registered by the SampleBot's `GoalHost`; `AddD2Automation` registers the `PortalTracker`, which `Bot`
    resolves. Departures, and why: (1) `TownVisitProfile`, `TownStep` and `TownTaskNames` moved from Activities (L4) into Town
    (L3), verbatim, in a commit of their own: `ITownVisits`, a Town role, names the profile, and an L3 file may not use L4
    (the layering rule reads the usings); the shipped PublicAPI entries are marked `*REMOVED*` and added again under Town.
    (2) Small roles where the tests would otherwise need the whole concrete role (convention (d), as at steps 11 and 12):
    `Items.IRoomMaker` (`MakeRoomForAsync`; the `InventoryKeeper`), `Town.IRepairBudget` (`RepairsAffordable`; the
    `RepairService`), and `IsWorthPickingUp` added to `IItemEvaluator` (section 5.4's gear questions, the loot's among them)
    rather than the policy taking the `GearEvaluator`. (3) The town's act map is asked through `IActMap`, not the
    `ActMapCache` (as at steps 9 and 12): the town is the act's first town level (the `Traveler`'s rule, which `Bot.Town`
    forwarded to) and a route's length `FindRoute(...)?.Count` (the `ActMapCache`'s). (4) The portals' roles are one parameter
    object, `TownPortalRoles` (as `WalkerRoles` at step 11), its cycle edges `Lazy` (the object click, the survival check, the
    fight, the teleport); the town trips take the visit and the repairs through `Lazy`, the pick-up the room. (5) Only the
    `PortalTracker` is registered, against the plan's list (convention (b)): the `LootCollector` and the `ShrineUser` take
    the walker (still hand-built), the `TownTripCheck` the `TownPortalService`, and that the `Retreat`, the movement and the
    caster, all still hand-built; they stay hand-built in Bot.Interaction.cs and Bot.Portals.cs and are registered with
    the walker and the movement. Tests: `InteractionTests`' `Rules` fakes the new roles (`IItemEvaluator`, `IRestockPlan`,
    `IRoomMaker`, the monster reads' `IHurtCheck` through `MoveWorld.Queries`, `ITownVisits`, `IRepairBudget`) over a real
    `FieldMode`, each call noted as before; the loose scroll is a real scroll beside a full tome; the NPC's screenshots are
    the `ProofTrail`'s moments (`FakeNavigation.Moments`); `TownPortalTests`' `Legacy` fakes the portals' roles over an act of
    five levels in a row (the routes the tests asked), the game's monsters through the monster reads, a real `PanelCloser`,
    `HazardService` and `ProofTrail`; `FoundationServicesTests` checks the `PortalTracker` is one a provider. The solution
    compiles; the D2Dotnet.Automation.Tests (all) and the SampleBot.Tests (all, built inside the repository, the
    architecture and golden tests among them, `IsWanted` and `BeltLayout` included) pass, but for
    `DecisionGoldenTests.Teleport_decisions` in the full run, which passes with its class, as seen since step 1.
    Deferred live check (step 13): under `supervise.sh` with `--trail`, items picked up as before (gold, potions into the belt
    by its layout, gear worth wearing or selling, quest items with room made for them, nothing with a monster she can hurt
    close); a valuable find with a full inventory takes her home by town portal for the selling visit and back through the
    same portal; town portals opened (cast from the tome's key, else a right click on it) and taken home, the portal back
    taken when nearer, with the arrival's ambush rule (a pack at the portal in a hit-and-run level: straight back to town)
    and the step clear of a boss at the arrival; her standing portal before a boss walked into; repairs trips when her gear
    is nearly broken or broken; NPC dialogs that never open pictured in the trail; no new Idle or Slow stretch.
    *Step 14, done.* `ILegacyTownServices` and `ILegacyMercenary` are retired: the files, their PublicAPI.Unshipped entries,
    `Bot`'s implementations (Bot.TownServices.cs's, with `ChoresOn`) and D2Dotnet.Tools' `ReadOnlyTownServices` are deleted.
    First, moved verbatim with their comments: TownChores' `StowCursorItemAsync` and `ClosePanelsAsync` (the seams'
    `StowCursorItemAsync` and `StowCursorAndClosePanelsAsync`) into `Items.CursorStower` (`StowCursorItemAsync(ui)`,
    `StowCursorAndClosePanelsAsync(ui)`, with `FreeSpot` and the grid's constants), and `SellLootHereAsync` with
    `SellInOpenShopAsync` (the seam's `SellLootToSmithAsync`) into `Town.LootSale` (`SellLootToSmithAsync(ui)`,
    `SellInOpenShopAsync(ui, items)`, with the shop's drop point); the visit's `GameUi` is passed in, and TownChores keeps
    one-line forwarders for its own callers (its other closes, the keys, the sale). The consumers take what the seams forwarded
    to, the same calls in the same order: the gold, the stash, the cube, the restock, the repairs, the identify, the cube
    upgrades, the mercenary, the runewords made and the base hunt a `Town.TownServiceRoles` (her as the heartbeat reads her,
    the act's map for the town, the `FieldMode` for `NoPotions`, the `InventoryKeeper` as `ICarriedItems`, `ICursorClearer`
    and `IRoomMaker`, the `PanelCloser`, the `CursorStower`, the `ObjectInteractor`, the `NpcInteractor`'s dialog close and
    the `LootCollector`, the last three `Lazy`, and the `ProofTrail`); the repairs the `LootSale`; the mercenary and the base
    hunt the `Traveler` (`Lazy<ITraveler>`), the `WaypointRegistry` (`HasBeenInAct(act, the act's own)`, as `Bot.HasBeenInAct`
    asked it) and the act's map for the difficulty and the seed; the mercenary the funds requests as `Town.IGoldRequests`
    (`Request(gold, forWhat)`, which `Farming.FundsRequests` implements); the shops the reader and the town visit's
    `MercenaryState` (`TownRoutine.State`) for whether the mercenary is dead (the seam's rule, moved verbatim into
    `ShopService`, its one user); the restock plan her, the act's map, the `FieldMode` and `ICarriedItems`; the runeword
    planner her read as a `Func<MainPlayer>` (the bot's `Player`, the tool's plain read). Departures, and why: (1) nothing is
    registered, against the plan's list (convention (b)): every one of these services takes the bot's hand-built panels
    (`InventoryPanel`, `GameUi`, `NpcDialog`, `VendorPanel`, the stash's, cube's and gold's), the walk's hand-built roles (the
    objects, the NPCs, the pick-up, the travel) or the `InventoryKeeper`, and `SellPolicy`, `GearStashPolicy` and the
    `RunewordPlanner` take the bot's `GearEvaluator` (`Bot.Items`, made by the bot); they stay hand-built in
    Bot.TownServices.cs and are registered with the panels and the walk. The `RunewordPlanner` and the `SellPolicy` stay in
    Bot.Session's lifecycle list, in order. (2) The roles are one parameter object, `TownServiceRoles` (as `TownPortalRoles`
    at step 13), its cycle edges `Lazy`. (3) A small role, `Items.ICarriedItems` (`HasItem`, `KeysCarried`, `TownPortals`,
    `LowestDurability`; the `InventoryKeeper`'s), so the restock plan's tests give what she carries without the keeper's
    panels (convention (d), as `IRoomMaker` at step 13). (4) The planner takes `Func<MainPlayer>`, not the `HeartbeatPlayer`,
    and the tool's runeword probe gives it `LiveGame.Player` rather than building read-only roles from `AddD2Automation`: the
    planner asks for nothing but her, the tool references no DI extension, and a heartbeat's guards (End, a death, the stuck
    watchdog) have no place in a read-only probe beside the bot; the bot's reads are what they were (its `Player`, a beat
    each). (5) The moved waits are the town's `TownWaits.WaitAsync` (TownChores' `Wait` loop on the game's clock under the
    same name, "TownChores.Wait", as the stage 63 moves made them), where TownChores slept synchronously; the clock and the
    times are the same. (6) The town is the act's map's first town level (`IActMap`, as at steps 9, 12 and 13: the
    `Traveler`'s rule, which `Bot.Town` forwarded to). Tests: `TownServicesTests`' `TownLegacy` gives the restock plan the
    act's town (`IActMap`), a `FieldMode` and `ICarriedItems`, her through `FakeGame.Heart`; `ItemsTests`' planner reads her
    from the fake game (`ItemsLegacy` gone); both seam facts now check the seams are gone (and `FundsRequests` is an
    `IGoldRequests`, the `InventoryKeeper` an `ICarriedItems`); `ItemGridGoldenTests` calls `CursorStower.FreeSpot` (the
    InventoryGrid golden file unchanged). The solution compiles; the D2Dotnet.Automation.Tests (all but the maps) and the
    SampleBot.Tests (all, built inside the repository, the architecture and golden tests among them: Runewords, StashGrid,
    CubePacking, InventoryGrid) pass.
    Deferred live check (step 14): under `supervise.sh` with `--trail`, a full town visit: items identified (Cain, else the
    tome), treasures stashed and upgrades taken out, the gold over the float stashed and what she lacks withdrawn, repairs at
    the smith (loot sold to him when short of gold, the repair tried again), potions, scrolls and keys bought (none but the
    cheapest while gold farming), cube rejuvenations and rune and gem upgrades made, runewords made in the bases carried,
    the shops looked over and the bases hunted across the reached towns, the mercenary resurrected or hired (gold farming
    asked for when he cannot be paid) and geared, an item left on the cursor put into the inventory before a panel closes,
    and loot sold to the smith; `d2dotnet`'s read-only probes (the runeword probe among them) still run beside the bot; no
    new Idle or Slow stretch.
    *Step 15, done.* `ILegacyEquipment` and `ILegacyQuestSteps` are retired: the files, their PublicAPI.Unshipped entries and
    `Bot`'s implementations (Bot.Quests.cs's, with `Bot.OldWeapon` and `Bot.GoToAsync`) are deleted, and so is the SampleBot's
    QuestEquipment.cs. Moved verbatim with their comments and wait names: QuestEquipment (`AnvilAsync`, `WearOldWeaponAsync`,
    `WearInHandAsync`, `Waiting`, the imbue panel's drop region and accept button) into `Items.QuestWeapons`, with the weapon
    Khalim's Will replaced as its `OldWeapon` and TownChores' `SlotRects` (the worn slots on the inventory panel), which the
    town chores now read from there; `Bot.GoToAsync` (the walk with the fight, in her level's grid, under
    `Traveler.AsTraveller`) onto the `Traveler` as `GoToAsync`, which takes the walk (`Lazy<IWalker>`) and the `IPlayerGrid`
    as optional constructor parameters. `EquipmentService` takes her read (`HeartbeatPlayer`: the seam's `CharacterName`, the
    bot's `Player().Name`) and the clicks (`IWeaponSwap`, the `QuestWeapons`'). `QuestServices` holds, in the seam's place,
    the roles it forwarded to: the reader (`ReadPlayer`, `ReadItems`, `ReadObjects`, `ReadMonsters`, `QuestState`, as the bot
    read them), her read, the `Traveler` (`Town`, `TravelToAsync`, `GoToAsync`), the `Walker` with the `IPlayerGrid`, the
    `LevelExplorer`, the `AreaClearer`, the `BossFighter`, the `ObjectInteractor`, the act's map for the presets, the
    `LootCollector` (the pick-up, the quest items kept), the `InventoryKeeper` (`HasItem`), the `NpcInteractor`, the
    `AreaTransitionWaiter`, the `WaypointTraveler`, the `HoradricCube` and the `ProofTrail`, each a property, and each of the
    seam's members is a one-line member of `QuestServices` by the same name over its role, so the 20 consumers changed only
    `Services.Bot.X` to `Services.X` (and `ILegacyQuestSteps` to `QuestServices` where a helper took the bot: `StaffProgress`,
    `KhalimsWillProgress`, the GameAgent's facades, `ObtainRunewordActivity`); `QuestContext.Bot` is `QuestContext.Services`.
    The town's WearOldWeapon task calls the `QuestWeapons` (its condition `KhalimsWillProgress.OrbSmashed(bot.QuestServices)`),
    the bot's `ILegacyActQuests.AnvilAsync` the `QuestWeapons`' `AnvilAsync`. Departures, and why: (1) the quests call the steps
    through `QuestServices`' members rather than each role directly: section 4.3 makes it the quests' one parameter object,
    and keeping the members (one line each over the role, the same calls the bot made) keeps every quest's body as it was,
    which a move should; the roles are public on it for what a quest needs beyond. (2) Small roles where the quests' tests
    would otherwise need the concrete role (convention (d), as at steps 11 to 14), each implemented by the role it names with
    exactly the members the quests call: `Navigation.IWalker` (the `Walker`), `ILevelExplorer` (the `LevelExplorer`),
    `IWaypointActivation` (the `WaypointTraveler`), `Combat.IBossFight` (the `BossFighter`), `World.ILevelPresets` (the
    `ActMapCache`, which gains `PresetPosition(area, objectClass)`, the `ObjectInteractor`'s `Act[area].FindPreset` over the same
    act map), `Interaction.IQuestLoot` (the `LootCollector`'s `PickUpNearbyAsync(range)` and a new `KeepQuestItem`, the bot's
    `QuestItems.Add`), `Interaction.INpcTalk` (the `NpcInteractor`), `Town.ITransmuter` (the `HoradricCube`), `Items.IWeaponSwap`
    (the `QuestWeapons`), and `GoToAsync` added to `ITraveler`. (3) Nothing is registered, against the plan's list (convention
    (b)): `QuestServices` takes the walk, the fights, the objects, the NPCs, the pick-up, the cube and the travel, all still
    hand-built by `Bot`, and the `QuestWeapons` the bot's panels (`GameUi`, `InventoryPanel`), the `ShopService`, the
    `LootCollector` and its `GearEvaluator`; they stay hand-built in Bot.Quests.cs and are registered with those roles. (4) The
    quest weapons' log lines go through `ILogger` (Information, written by the `ActivityLog` as `Bot.Log` wrote them) in the same
    words. Tests: `QuestFakes`' `FakeQuestBot` fakes the roles (each step noted in `Calls` as before), the game's reads a
    `GameReader` over its fake game, her read a heartbeat, the trail a real `ProofTrail` whose moments are noted as "Proof ...";
    `Services()` makes the real `QuestServices` over them, which the quest, goal and agent tests now run; `QuestShapesTests`
    checks the seams are gone, the roles implement their small interfaces and each `QuestServices` step goes to its role;
    `TravelerTests` checks `GoToAsync` walks with the fight in her level's grid under the travel flag and says so without a walk.
    The solution compiles; the D2Dotnet.Automation.Tests (all but the maps) and the SampleBot.Tests (all, built inside the
    repository, the architecture and golden tests among them, QuestRunner's included) pass.
    Deferred live check (step 15): under `supervise.sh` with `--trail`, Charsi's imbue (an item she can wear onto the anvil,
    her worn armour or weapon taken off for it when she carries none, the accept clicked, a rare back), Larzuk's sockets and
    Anya's personalizing; Khalim's Will worn for the Compelling Orb, the orb smashed and her old weapon worn again (also by the
    town's WearOldWeapon task after a restart mid-quest, by the id kept on disk); the Hellforge Hammer worn at the forge and the
    old weapon back; Den of Evil, Sisters' Burial Grounds and the tomb quests (the Seven Tombs, the Summoner's) run their shapes
    as before: the travel, the boss walked to as a traveller, the level explored, the fights, the chests and the pick-up, the
    quest items kept, the NPCs talked to, the waypoint taken on arrival, the cube's transmutes, the trail's screenshots; no new
    Idle or Slow stretch.
    *Step 16, done.* `ILegacyActQuests` is retired: the file, its PublicAPI.Unshipped entries, `Bot`'s implementation and
    Bot.Quests.cs are deleted (its two hand-built properties, `QuestServices` and `QuestWeapons`, are in Bot.Interaction.cs).
    The roles it forwarded to are handed to the `QuestServices` together as `Quests.ActQuestRoles` (as `WalkerRoles` and
    `TownPortalRoles` are), and each of the seam's members is a one-line member of `QuestServices` by the same name: the
    act's number and difficulty over the `IActMap`; `Data`; `Profile` over the `CurrentGame`'s (the game scope's, else her
    class's); the menus, in a game and at the character selection over the reader; `InputCount` over the `InputStats`; the
    presets over the `ILevelPresets`; `NearestWalkable` over the `WorldGrid` in her level; `Enemies` over the `MonsterQueries`;
    the walk without a fight over the `Walker`; an object by its unit over the `ObjectInteractor`; a monster by its unit over
    the `FightEngine`; the fight that passes some over over the `AreaClearer` (`FightNearbyAsync` takes `worth`); the new games
    over the `GameSessionManager`; the acts and waypoints on record over the `WaypointRegistry`; a waypoint activated over the
    `WaypointTraveler`; the cinematics over `Cinematics`; the NPC's menu over the `ShopService`; the dialog closed over the
    `NpcInteractor`; a key over the `IGameInput`; `Failure` over the `ProofTrail`; the quest log pictured over the
    `QuestLogProof`; the anvil over the `QuestWeapons`; her portal over the `TownPortalService`; the inventory, the panels
    closed and the orifice's panel over the new `Quests.QuestPanels` (the `InventoryPanel`, `GameUi`, `PanelCloser` and
    `ImbuePanel`); the cursor over the `InventoryKeeper`; the mana over the `FieldUpkeep`. The acts parameter is gone from
    every quest, tactic and errand, `Act1Quests.All` to `Act5Quests.All`, `SevenTombs.TrueTomb`,
    `ArcaneSanctuary.ToCanyonAsync`, the `QuestCatalog` and its `Build`, and the `GameAgent`; their bodies changed only
    `_acts.X` to `Services.X`. The bot's forwarders whose last caller was the seam went too (`FightAsync`,
    `FightNearbyAsync`, `UseObjectAsync`, `OpenPortalHereAsync`, `ReturnThroughPortalAsync`, `ActivateWaypointAsync`), with
    `Shop.ChooseOptionAsync` and `Shop.ChooseOptionByKeysAsync`. Departures, and why: (1) the quests take the steps through
    `QuestServices`, not each role in their constructors, as at step 15. (2) Small roles so the quests' tests fake them
    (convention (d)), each implemented by the role it names with exactly the members the quests call: `World.IWalkableGround`
    (`WorldGrid`), `Session.INewGames` (`GameSessionManager`), `Interaction.ICinematics` (`Cinematics`), `Town.INpcMenu`
    (`ShopService`), `Town.ITownPortalHere` (`TownPortalService`), `Items.IRewardAnvil` (`QuestWeapons`),
    `Survival.IManaTopUp` (`FieldUpkeep`), `Steps.Panels.IQuestLogProof` (`QuestLogProof`) and `Quests.IQuestPanels`;
    `ILevelPresets` gains `NpcPresets`, `LevelPlaces` and `PresetPositions`, `IWaypointActivation` `ActivateWaypointAsync`.
    (3) The profile is a `Func<CharacterProfile>`: the `CurrentGame` is the DI extensions', above the library, and an
    `ICharacterProfileProvider` alone would miss the game scope's. (4) `QuestCatalog` is not registered, against the plan's
    list (convention (b)): it is built from the `QuestServices`, the `GearEvaluator` and the movement, all still hand-built
    by `Bot`; the `QuestRunner` builds it until they are registered, and it is registered with them.
    Tests: `QuestFakes`' `FakeActBot` is merged into `FakeQuestBot`, which fakes the `ActQuestRoles`' roles (each step noted
    in `Calls` as before, a failure by the picture the trail asks for it), so every quest, goal and agent test runs the real
    `QuestServices`; `QuestShapesTests` checks the seam is gone, the roles implement their interfaces and each step goes to its
    role.
    The solution compiles; the D2Dotnet.Automation.Tests (all but the maps) and the SampleBot.Tests (all, built inside the
    repository, the architecture and golden tests among them, QuestRunner's included) pass. `Teleport_decisions` failed in one
    of two full runs (a first landing 15609,5265 in the golden's 15603,5259's place) and passed in the other and twice alone;
    nothing this step changed is in it, and its cause was not looked for.
    Reviewed: each member of `QuestServices` against the seam's and the bot's forwarder it replaced, and each quest's body with
    the rename undone: no defect found in what runs. One thing did change: the roles are made with the `QuestServices` (the
    `QuestRunner` is, before a game is entered), no longer at the first call; `QuestRunner_is_made_without_a_read_of_the_game`
    pins that making them reads nothing of the game and sends it no input.
    Deferred live check (step 16): under `supervise.sh` with `--trail`, one quest of each act plays as before: the Den of Evil;
    Radament's Lair, the Summoner and Duriel (the true tomb found, the staff put in the orifice, the portal left standing and
    taken back after a death or a trip to town); Mephisto's moat trick (the mana topped up, the portal opened), the council, the
    Golden Bird's potion drunk and the Hell Gate's cinematic; Diablo's seals; the cages, the Ancients and Baal's waves (Baal on
    his throne passed over). Akara's respec and the rewards at the anvil, the missing waypoints activated, Warriv's, Meshif's
    and Tyrael's ways east; the quest log's pictures in the trail; the end cinematic skipped and `NextDifficulty` starting a
    game on the next difficulty; no new Idle or Slow stretch.
    *Step 17, done.* `ILegacyFarming` and `ILegacyLevelling` are retired: the files, their PublicAPI.Unshipped entries, `Bot`'s
    implementation (Bot.Farming.cs keeps the provider's `Funds` and `AreaDifficulty`) and the `QuestRunner`'s are deleted.
    `CharacterBuild` is in `Build`: the record (its tables by class, `From` a plan) with the Strength goal as a function of the
    difficulty and her level, all it read; what spends by it (`SpendPointsAsync`, `NextStat`, `StrengthFor`, `NextSkill`,
    `Spendable`) is `Build.PointSpender`, moved verbatim over the `HeartbeatPlayer`, the reader, the `IActMap`, the skill
    table, the `GearEvaluator`, the `IQuestProgressStore`, the profile and the caller's `GameUi`. `GoldFarmRun` and `BossRun`
    take the `Farming.FarmRoles` (the reader, the act's map, the `ITraveler`, the `ILevelExplorer`, the `IQuestLoot`, the
    `INewGames`) and each what only it asks: the gold farming her read, the waypoints on record, the `ITownVisits` and
    `Farming.FarmingMode` (no potions, chests within 30, drops within 25 while on); the Countess runs the `ICarriedItems`, the
    `ICountessTargets` and the `IBossFight`. `LevellingActivity` takes the `Activities.LevellingRoles`;
    `LevellingAreaSelector` the act's map, the travel, her read, the waypoints and the quests; `EscalatingLevelPolicy` the
    act's map and the reader. `QuestDone` and `EnterTristramAsync` are `Quests.LevellingQuests`', over the `QuestCatalog`.
    Registered: `FundsRequests` (also as `IFundsRequests` and `IGoldRequests`) and `AreaDifficultyMemory`. The options stay
    where the `QuestRunner` sets them (gold farmed below 1,000 from level 11, the Countess from level 12). The bot's
    forwarders whose last caller was a seam went too (`ForgetPortal`, `IsAvoided`, `ObjectReach`, `ShrineReach`,
    `PickupReach`, `HasItem`, `PickUpNearbyAsync`). Departures, and why: (1) `GoldFarmRun`, `BossRun`,
    `LevellingAreaSelector`, `LevellingActivity`, `EscalatingLevelPolicy` and `PointSpender` are not registered, against the
    plan's list (convention (b)): the travel, the explore, the pick-up, the session, the town visit and the gear evaluator
    are still hand-built by `Bot`. The `QuestRunner` makes them (`Bot.PointsOn` the spender), and they are registered with the
    roles they take. (2) Small roles so the tests fake them (convention (d)): `Build.IPointSpender` (`PointSpender`),
    `Activities.ILevellingQuests` (`LevellingQuests`), `Items.ICountessTargets` (`RunewordPlanner`),
    `Interaction.IPickupReach` (`LootCollector`) and `Interaction.IObjectReach` (`ShrineUser`). (3) One `PointSpender` a
    `GameUi`, as the two callers each clicked through their own.
    Tests: `LevellingFundsFarmingTests`' two seam fakes are fakes of the roles, the steps asserted in the same order, with the
    real `Retreat`, `PortalTracker` and `FarmingMode`; the profile tests and the golden `CharacterBuild` ask the `PointSpender`
    (the golden unchanged); new: the registered two are one a process, the farming flag on the field's mode, and
    `LevellingQuests` over the real catalogue.
    The solution compiles; the D2Dotnet.Automation.Tests and the SampleBot.Tests (all, built inside the repository, the
    architecture and golden tests among them) pass.
    Deferred live check (step 17): under `supervise.sh` with `--trail`, a level-up's stat and skill points are spent as before
    (in the plan's order, Strength for her gear, the panels closed after) at the run's start, at a visit to town and while
    levelling; below the level wanted she levels in the guide's areas (Tristram through the Cairn Stones' portal), comes home
    from one too dangerous and goes elsewhere, not back by its portal, and leaves an area that drove her out twice at a level
    out, also after a restart; below 1,000 gold from level 11 she farms gold first (no potions bought or drunk, chests and
    drops gone for from farther off), sells in town, and the usual ways are back after; the Countess runs come after Akara's
    respec, from level 12, for a runeword worth having; no new Idle or Slow stretch.
    *Step 18, done.* The town visit is the library's. `Activities.TownTasks` (the SampleBot's TownTasks.cs, moved) holds the
    ordered list of tasks, the names, conditions, why and why-not strings verbatim, the `TownRoutine` over it and the visit
    under way (`TownVisit`: its chores and its `GameUi`), and implements `ITownVisits` (a visit asked without panels of its own
    gets a new `GameUi`, as before). The tasks take the services through `Activities.TownTaskRoles` (the repairs, the
    mercenary, the base hunt, the identify, the stash, the cube's upgrades, the runewords made, the restock, the gold, the
    corpse's gear, the runewords, the pick-up, the quest weapons, the belt, the dialog's close and the quests' services, for the
    Compelling Orb), not the `Bot`. The chores still the SampleBot's are reached through `Activities.ITownChores`, TEMPORARY
    scaffolding deleted at step 19 (public, so listed in PublicAPI.Unshipped until then), one made a visit by the factory `Bot`
    gives. `Shop.cs` and `StashPanel.cs` are deleted, and every `TownChores` member that only forwarded to a service (the gold,
    the identify, the repair, the shops looked over, the base hunt, the mercenary, the grid's questions, the smith, Cain, the
    whole visit), with `Bot.LowestDurability` and `Bot.RecoverQuestItemsAsync`, whose last callers those were; their callers
    call the service.
    Departures, and why: (1) `TownTasks` and the `TownRoutine` are not registered (convention (b)): the services they take are
    still hand-built by `Bot`, which makes `TownTasks`; the `GoalHost` registers it as `ITownVisits`, as before. (2) The
    `TownVisitState` is registered (also as `MercenaryState`): the roles now hold the mercenary's service, which read the state
    off the routine, a construction cycle otherwise. (3) Whether the visit's hire went without for want of gold (TownChores'
    `_mercenaryWantsGold`) is the `TownVisit`'s, so the hire and the hire with the sale's gold need no chore. (4) The tasks' own
    views of the services' state (`RepairTask.NoRepairUntil` and the like) were read by none and are gone; the task classes are
    internal, a task of one's own implements `ITownTask`.
    Tests: the golden TownVisits asks the library's `TownTasks` (the golden unchanged), and that each visit has chores and
    panels of its own while it lasts; `TownRoutineTests` that the mercenary's state is one a process; the inventory, stash and
    vendor goldens and the shop's numbers ask the library's members (the goldens unchanged); the tests that only compared a
    forwarder with its target went.
    The solution compiles; the D2Dotnet.Automation.Tests and the SampleBot.Tests (built inside the repository, the
    architecture and golden tests among them) pass, but for `DecisionGoldenTests.Teleport_decisions` in the full run: the
    order-dependent Black Marsh line seen at steps 1 and 2; the DecisionGoldenTests pass when run on their own.
    Deferred live check (step 18): the panel lists the town visit's tasks and reasons as before; a Full, a Quick and a Selling
    visit run the same tasks in the same order; a mercenary the gold did not reach is hired after the sale of the same visit;
    he is known dead by the shops' menu (the Trade row under Resurrect and Hire) and by the visit alike; no new Idle or Slow
    stretch in town.

    *Step 19, done.* The chores' own work is the library's, in six L3 services, verbatim with its comments, committed by group.
    Gear: `Items.GearWearer` (the upgrades worn, a set's items, the wand on the weapon swap, whether something worn is broken;
    the rings' slots) and `Town.GearShopper` (an empty slot filled from the smith's goods, her bow's ammunition). Inventory and
    belt: `Items.InventoryPacker` (what she carries logged, the packing, the keys merged, the free block made again) and
    `Town.BeltStocker` (whether the belt runs short, the potions topped up, the extra mana columns drunk). Selling:
    `Town.TownSeller` (the visit's sale and who buys in each town, the leftovers identified and sold). The visit's ends:
    `Town.TownVisitEnds` (whether she is in her act's town, her corpse there and its pick-up, the quick visit announced, the
    close of a visit). They take the library's roles (the `TownServiceRoles` for her, the act's town, the cursor, the panels,
    the dialog and the pictures), hold nothing between visits and are passed the visit's `GameUi`, as the town's other
    services are. `TownTasks` calls them through the `TownTaskRoles`; a visit (`TownVisit`) has its panels and whether its hire
    wants gold, no chores. Deleted: `TownChores.cs`, `Bot.TownVisits.cs` (`VisitTownAsync`: the callers ask `TownTasks`), the
    temporary `ITownChores`, `Migration.ILegacyTown` with its PublicAPI entries, and `Bot`'s `ClearCursorAsync` and
    `MakeRoomForAsync` forwarders, whose last caller was TownChores.
    Departures, and why: (1) the services are not registered in `AddD2Automation` (convention (b)): the inventory keeper, the
    panels, the gear rules and the stash they take are still hand-built by `Bot`, which makes them too (Bot.TownServices.cs);
    the `GoalHost` registers the `TownTasks`, its `TownRoutine` and the `ITownVisits` from it, and the --town run resolves
    them. They are registered at step 21, with the rest. (2) `TownRoutine` takes a small role, `Activities.IVisitedTown` (she is
    in town, her corpse is, the close), which `TownTasks` gives it over the `TownVisitEnds` and the panels of the visit under
    way: the routine knows no panels, and its tests and the golden visits close nothing. (3) The waits are awaited on the game's
    clock under the same names, TownChores' `Wait` loop the town's `TownWaits` (as at step 14), and so is the 700 ms after each
    potion drunk off the belt (`FreeBeltForHealingAsync`), which slept. (4) The hire, the hire with the sale's gold, the selling
    visit, the shop's drop point and the worn slots' rectangles had moved already (steps 14, 15 and 18); `PotionReserve` was
    read by none and is gone.
    Tests: `TownRoutineTests` and the golden TownVisits close the visit through the `IVisitedTown` (the golden unchanged; its
    conditions, the corpse, what is broken, the short belt and the leftovers, are asked of the new services), that each visit
    has panels of its own while it lasts, and the buyers of every town asked of the `TownSeller`. The clicks of the moved
    chores have no test of their own, as before.
    The solution compiles; the D2Dotnet.Automation.Tests pass (467, built inside the repository). The SampleBot.Tests pass but
    for two in the full run, each passing on its own: `DecisionGoldenTests.Teleport_decisions` (the order-dependent Black Marsh
    line seen since step 1) and, once, `HeartbeatTests.LongClockWait_BeatsWithin_AndLastsWhatWasAsked` (14 beats counted for 15;
    it passed four times over when its class was run alone, and tests the clock, which this step does not touch).
    Deferred live check (step 19): a Full town visit with screenshots: the upgrades worn (a set's items together, a ring in the
    right slot, the wand on the weapon swap, a quiver in the other hand), an empty slot's item and the arrows bought from the
    smith, the inventory packed, the keys merged and the 2x4 block free, the right items sold and kept (the "Carried, not
    sold" lines as before), the leftovers identified and sold, the mercenary hired with the sale's gold, the potions topped up
    and the extra mana columns drunk; her corpse picked up in town; a Quick visit (its line, the broken item repaired or
    replaced); the panels closed and the cursor empty after each visit; no new Idle or Slow stretch in town.
    *Step 20, done.* No seam to the SampleBot is left: `ILegacyGoalRunner` and `ILegacyAgent` are deleted with their PublicAPI
    entries, and with them the `Migration` folder and namespace. The SampleBot's `QuestRunner` is the library's, in three.
    `Goals.ActivityPreparation` is what it did round each try (the seam's members, verbatim with their comments: the dialog
    closed and the aim checked once a run, the low life, the start out of town, the corpse in town, the one-time lines, the
    healer, the points, the keys, the rewards, the books, the Quick or Full visit; the try's title, potions rule and hook line;
    the proofs and the ways out), over the `ActivityPreparationRoles`. `Goals.IActivityPreparation` is the role the
    `GoalRunner`, its interrupt handlers and the `UnexpectedErrorHandler` take instead of the seam, with `BeginRun` (the first
    look taken again at each difficulty) and `CollectRewardsAsync` besides. `Goals.QuestRunner` is the run: the goal, the
    rewards, the "Every quest the bot knows is done" line, `NextDifficulty` and again; `Next`, `Activities`, `Catalog`, `IdOf`.
    The `GameAgent` takes the `ITownVisits`, the `ITownHealer`, the `ITownPortalTrips` and the `Retreat`; its `Town.VisitAsync`
    does what the seam's did (to town when she is out, the healer, the visit). Deleted: Quests.cs, Bot.Agent.cs, and `Bot`'s
    forwarders whose last callers they were. `LevellingActivity` did not take the seam any more (step 17).
    `AddD2Automation` registers the `PriorityActivitySelector` (and `IActivitySelector`) and the `ActivityContext`; the
    `GoalHost` the `QuestCatalog`, the goal, the `LevellingAreaSelector`, the `IActivityPreparation`, the `GoalRunner`, the
    `QuestRunner` and the `GameAgent`; --plan reads the activities, `IdOf` and the guide's areas from them.
    Departures, and why: (1) the goal, the runner, the preparation and the agent are made by `Bot` (Bot.Goals.cs) and
    registered by the `GoalHost`, not by `AddD2Automation` (convention (b)): the quests' services, the farm's roles, the town
    visits and the session they take are hand-built until step 21. (2) A role `Steps.IAimCalibration` (the `GameWindowAim`'s
    `Calibrate`, registered by `AddWindowsGameInput`), since the library cannot name the Windows aim. (3) The visits are asked
    of the `ITownVisits`, which clicks through a `GameUi` of its own (as the town trips' have since step 18), not the
    preparation's: all a `GameUi` keeps is the window's calibration, read from the same store. (4) The level wanted's and the
    handlers' loggers, and every line, are as they were; the waits keep their names ("QuestRunner.ReadBooks").
    Tests: `ActivityPreparationTests` (the first preparation's order and lines, once; the Quick and the Full visit; a start out
    of town with and without a portal; the low life; the rewards asked once and only in their act's town; a book read; the
    try's title, potions and hook line; the run over two difficulties; no type in the `Migration` namespace), `GoalRunnerTests`
    and `GameAgentTests` over the new roles (the agent's retreat now the real `Retreat`); the QuestRunner golden is unchanged.
    The solution compiles; the D2Dotnet.Automation.Tests pass (built inside the repository) and the
    SampleBot.Tests. `LayeringTests`' exception for the seams is dead, and goes at step 23.
    Deferred live check (step 20): a run from a new character: the first preparation's lines (the timings, stats, skills and
    waypoints missing), the rewards collected from their givers, the books read, the quests in the catalogue's order,
    `d2dotnet run act 2` through the `GameAgent`, and --plan's list and next pick.

    *Step 21, done.* `Bot` is gone: every `Bot.*.cs`, BotClock.cs (the static clock and generation, `BotLogger`), BotDiagnostics.cs,
    BotFiles.cs, BotHeartbeat.cs, BotRouteSource.cs, BotStores.cs and GlobalUsings.cs (the `Slot` alias; the exceptions' aliases were
    Bot.Exceptions.cs's). `AddD2Automation` registers every role of the library, in partial files by area
    (AutomationServiceCollectionExtensions.Character, Navigation, Combat, Survival, Town and Goals.cs), each a factory translated from
    the property of `Bot` that made it: the tactics, the legs, the interjections, the stuck handlers and the lifecycle handlers in their
    order, each list one registration; the interfaces aliases of the one instance (`TryAddRole`); what `Bot` passed as a `Lazy` or a `Func`
    passed as one still. The act cache sets the gear evaluator's difficulty and runeword bases when it generates an act (was
    `Bot.ActGenerated`). The SampleBot keeps its choices in SampleBotServices.cs (`AddSampleBot`): `BeatOnWait`, Akara's Trade height,
    the gold farming, the Countess runs and the goal. `GoalHost.Run.cs` makes one provider once the game is attached and the hook is in
    (the title screen and the character selection use its clock, stores and loggers with windows of their own) and asks it for each
    role; the log, its reporter and bus are made first, for the hook's installation, and registered as instances. The watchers
    (BotHostedServices.cs) are started with the provider. D2Dotnet.Tools' `GameSession.From(provider, output)` makes the commands'
    session. The overlay's paths are `WalkRouteSource` (D2Dotnet.Overlay), which `AddOverlay` uses when no `IRouteSource` is registered.
    Departures, and why: (1) "every role is registered by now" was not so: about 80 roles were still made by `Bot`, and were registered in
    this step. (2) The preparation and the point spending share one set of the panels' clicks, as `Bot.RunUi` was, through a
    private record of the registrations (`RunPanels`), keyed services being out; --spend-points clicks through it too, and --town's
    visit through the `ITownVisits`' own. (3) `AddWindowsGameInput` reads her position by default as the beat's player, as
    `Bot.Player()` did, so no host passes it. (4) `AddD2Automation` calls `AddCharacterProfiles`, so a profile registered before or
    after it is used either way.
    Tests: `TestBot` is replaced by `GoldenServices` (the SampleBot's own registrations over the replayed reads), from which the golden
    tests resolve the roles; each has a clock, a log and a bus of its own. New `CompositionRootTests`: every registration resolves
    (factories are opaque to `ValidateOnBuild`), any role may be the first asked, what `Bot` held once is held once, the lifecycle
    handlers are one list in order. `NoSwallowedInterruptsTests`' list names the host's three catches by the library's types (the
    aliases are gone; the same catches). The goldens are unchanged. The SampleBot.Tests (791), the D2Dotnet.Automation.Tests (483)
    and the D2Dotnet.Tests without the Maps oracles (704) pass, built inside the repository.
    Deferred live check (step 21): the whole Normal run under `supervise.sh` with `--trail` from a new character (the decisive check
    that the wiring is faithful): the watchdog, hang probe and idle log fire as before, the overlay's paths draw, `d2dotnet
    run/visit/home` commands work.
    *Step 22, done.* The SampleBot is its composition root: Program.cs, BotOptions.cs, GoalHost.cs (the run modes, --plan's printout
    and the exit codes) and SampleBotServices.cs (the goal, the gold farm and the Countess runs, Akara's click seed,
    `BeatOnWait`), 394 lines in all. Moved, verbatim with their comments: the recording into `D2Dotnet.Automation.Diagnostics.Recording`
    (`SnapshotRecorder`, `SnapshotRecording`, `RecordedInput`, `RecordedEntry`... public; the JSON context and its converters
    internal) and its input decorator into Steps (`RecordedGameInput`, beside `InstrumentedGameInput`); the watchers into
    `D2Dotnet.Automation.Diagnostics` (`Watchdog`, `HangProbe`, `IdleMonitor`, `ProofTrailWatcher`, each a `GameWatcher`);
    GoalHost.Run.cs's entry into `GameAttachment.Attach` (D2Dotnet.Automation.Windows, `GameAttachmentOptions`: the program's name
    for the mutex, read only, the launch, `Record` for --record; in the old order: the mutex, the launcher, the process, the
    offsets, the recording, the missing offsets' warnings, the hook) and `AddAttachedGame` (the window, the input over window
    messages or every send refused, the clicks), and `Session.GameEntrance` (the title screen, the offline character selected with
    its pictures, the start, the not-in-a-game and the online checks). The DI extensions add `AddD2Dotnet(install)`, `RunLog` and
    `AddRunLog` (the log made before the provider), `AddGameEntrance`, `AddGameWatchers` and `AddProofTrail`.
    Departures, and why: (1) the watchers are no hosted services: no package references Microsoft.Extensions.Hosting (section 3.1,
    `PackageTests`), so they are services of the game's provider, started together by `GameWatchers.Start()` where
    `RunningBot.Started` was called (the same flow, the same order), and stopped as that provider is disposed, at the run's end,
    rather than by the host a moment later. `RunningBot` and `BotWatcher` are gone. (2) `GameEntrance` is in Session (L3), not in the
    Windows project (L2, which may not use `GameEntry`): it reaches the window through a Steps role, `IGameEntryWindows`, which
    `AddAttachedGame` registers, and so is OS-neutral and tested without a game. (3) `--new-game`, `--town` and the other modes
    are the GoalHost's switch, in the same order of precedence. (4) Against section 9's sketch, today's behaviour is kept: the
    host gets no raw arguments and no section of it binds the automation's options (BotOptions turns the old flags into
    configuration); the game's provider is one of its own, built in the GoalHost once the game is attached, since which input is
    registered depends on the hook; `AddWindowsGameInput` takes the hook, and what the sketch gave it as options
    (`LaunchIfNotRunning`) is `GameAttachmentOptions`'; the gold farm and the Countess runs are `PlacedActivity` registrations, and
    the goal is `CompleteDifficulty` (since the final review `CompleteEachDifficulty`: only that goal goes on to the next difficulty,
    which the run did after a goal of the host's own too).
    Tests: `GameEntranceTests` (a game already, the title screen's keys, an online character and an online game refused, no
    offline character to select, a look only, the pictures and the lines), `AttachedGameTests` (a second program of the name
    refused; without a hook every send refused, and written down when recorded), `GenericHostTests` (the watchers' order, thread and
    stop; exit code 1 before the run, a failed run's exception; the SampleBot's four files under 400 lines),
    `CompositionRootTests` (the watchers resolve, in their order). `NoSwallowedInterruptsTests`' list follows the moved catch. The
    SampleBot.Tests (796), the D2Dotnet.Automation.Tests (490), `PackageTests` and `NoRealInputTests` pass.
    Deferred live check (step 22): a start from the title screen, and one from the character selection with another character
    selected (the offline character played last chosen, "offline-character-selected" pictured); an online character refused with
    exit code 1; `--plan` beside a running bot (no hook touched, the bot plays on); a second bot refused ("Another SampleBot is
    running; stop it first.", 1); `--record` writing a recording with the clicks' "Target" entries; `--trail`'s pictures, the
    watchdog's, hang probe's and Idle lines as before; Ctrl+C exiting with 1, End with 2.
    *Step 23, done.* Stage 69 closed. `LayeringTests` lost the seams' entry and constant. `PublicAPI.Shipped.txt` took over every
    entry of the Unshipped files, sorted; no seam's entry was left. The tests: a new project, D2Dotnet.Automation.Windows.Tests
    (26 files); 34 files went to D2Dotnet.Automation.Tests, whose Linux job now covers the quests, the goals, the town, the
    panels, the heartbeat and the stores; SampleBot.Tests keeps 6. Moved with them: the fakes several projects need, out of the
    tests that held them (`RecordingGameInput`, `Privates`, `GoalFakes`, `GameAgentFakes`) and linked where they are used; the
    trail's tests out of `ScreenshotTests` (`ProofTrailTests`, no Windows needed); the three QuestRunner golden tests into
    `QuestRunnerGoldenTests`, over the SampleBot's registrations, as they pin its goal. The checks that the SampleBot keeps no
    type that moved are one test (`SampleBotServicesTests`) instead of a line in each area's.
    Departures, and why: (1) the public API is shipped rather than left in Unshipped, as this stage's first line asks. (2)
    `NoMutableStaticsTests` stays in SampleBot.Tests (the one output with every assembly) and now reads D2Dotnet.Tools too.
    The golden files are unchanged. Built inside the repository: D2Dotnet.Automation.Tests (971), D2Dotnet.Automation.Windows.Tests
    (281), SampleBot.Tests (35, one of them since the review's commit) and D2Dotnet.Tests without the Maps oracles (704) pass.
    *Step 23, reviewed:* the public API lists the same entries as before (but those marked removed), and the test methods
    and cases are all there (the "keeps none" checks gathered in one). Put back, which that one did not hold: no input, hook or window
    type of the SampleBot's own under any name, and none of its files reaching WinForms or the overlay directly (`SampleBotServicesTests`).
    *Step 24, done.* Section 4 said a role is replaced by registering one's own first; that held for the interfaces
    registered and for the consumers that asked by them, which was not all. (1) Registered now, as aliases of the one
    instance: `ILevelPresets` (`ActMapCache`), `IWalkableGround` (`WorldGrid`), `INpcMenu` (`ShopService`),
    `IQuestLogProof` (`QuestLogProof`), `IRewardAnvil` and `IWeaponSwap` (`QuestWeapons`), `IBeltRefill` (`BeltRefiller`)
    and `ICountessTargets` (`RunewordPlanner`); and as roles of their own, made before inside another's factory with the same
    arguments, `IQuestPanels` (`QuestPanels`) and `IImmunityPolicy` (`ProfileImmunityPolicy`). The factories that took the
    classes for them (`ActQuestRoles` and `QuestServices`, `EquipmentService`, `BeltRefillInterjection`, the run's
    `QuestLog`, `ImmuneTarget`, the SampleBot's `BossRun`) resolve the interfaces. (2) Where a service used only what the
    interface has, its constructor, its field and its factory take the interface: `IWalker` (the boss tactics,
    `LootCollector`, `NpcInteractor`, `ObjectInteractor`, `LevelExplorer`, `SeamCrosser`, `WarpTraveler`,
    `StandingOnWarpObstacle`, `ArcaneSanctuaryLeg`, `WaypointTraveler`, `CorpsePickup`), `IStraightWalk` (two stuck
    handlers, `CorpsePickup`), `ITraveler` (`NpcInteractor`), `IWaypointActivation` (`ActivatePassingWaypointLeg`),
    `INewGames` (`NewGameLeg`, `DeathRecovery`), `IItemEvaluator` (`QuestWeapons`, `GearShopper`), `INearbyLoot` and
    `IObjectUse` (`ShrineUser`), `INpcTalk` (`TownHealer`), `ITownHealer` (`GameSessionManager`), `INearbyFight`
    (`FieldUpkeep`), `ITransmuter` (`RestockService`, `CubeUpgrades`), `ITownPortalHere` (`PortalFirstBossTactic`),
    `INpcMenu` (`IdentifyService`), `IWeaponSwap` (`TownTaskRoles`), `IActMap` (`SpotDescriber`, `WorldGrid`,
    `FieldUpkeep`, `SurvivalContextReader`), `IGameClock` (`IdleMonitor`, the entrance, the attached game's window and
    input) and `IScreenAim` (`StallDiagnostics`); the `GoalHost` asks by interface too (`--plan`'s levelling areas through
    `ILevellingAreaSelector.Choose`, which is `GuideAreas`). Every instance, lifetime, `Lazy<T>` and `Func<T>` is as it
    was, so nothing she does changes.
    Departures, and why: (a) no interface was widened, so the consumers that use more keep the class; section 4 lists them
    and what that means for a replacement (`IMercenaryKindCheck` has none left to change: the two that resolve the
    `MercenaryService`, `BaseHunter` and the town's tasks, ask for the hire and his gear). (b) `IVisitedTown` is not
    registered: it is private to `TownTasks`. (c) The changed constructors are edited in `PublicAPI.Shipped.txt` (31
    entries of D2Dotnet.Automation, one of .Windows), as step 23 did: nothing has been published; the Unshipped files stay
    empty.
    Tests: `RoleRegistrationTests` (the whole of `AddD2Automation` over stand-ins for the host's window and input, no game
    installed: each alias the same instance as its class; an `IWalker` registered first is the one every consumer of the
    interface holds, found by walking the roles' fields; the same for the quests' panels, the immunity's policy, the
    presets and the NPC menus; and a public role interface the library implements without a registration fails, unless
    listed with its reason: the fixed lists and chains, the markers, the optional and the host's). The goldens are
    unchanged.
    *Step 24, reviewed:* no change of behaviour found: each interface has the class's signatures and defaults (but the
    `INearbyLoot` pick-up, which is the class's default range), the SampleBot registers none of the roles itself, and every
    service that still takes a class uses a member its interface lacks. Section 4's lists gained the roles they left out.
    Deferred live check (step 24): a run starts and walks, talks, loots and shops as before (the wiring only changed).
    *Step 25, done.* Comments only, in D2Dotnet.Automation: what the stages' headers and XML docs still told as present
    (the seams, the bot's forwarders, the SampleBot's aliases, work "until it moves") is in the past, or names the role
    that does it now; the history stays. `TownVisitState` is a singleton like the town's services: scoping it to a game
    (section 8.3) would be a behaviour change of its own.
    The wait names `TownChores.*` and `SkillBinder.Bind` are kept on purpose, though their classes are gone: the idle log
    compares with stage 1's baseline by name.
    Deferred live check (step 25): none of its own (no code changed).
    *Step 25, reviewed:* every line the step changed in the code is a comment, so no behaviour changed. One comment was
    wrong (the corpse's pickup and the healer turned asynchronous at stage 64, not 63: `DeathRecovery`), and some still told the
    old state as present: the fallback profiles and the profile's slots, the activity's context, `IMovement`, the restock's
    `UsesMana`, two names of `Bot`'s gone, and two comments in the tests. Comments again, nothing of its own to check live.
    *Step 26, done.* No code changed. The `behaviour:` commits made beside the last steps (the smith and a broken item worth
    repairing, the rest before a hop, the route round packs, a fight left early, the price the game shows) had left 31 lines in
    D2Dotnet.Automation's `PublicAPI.Unshipped.txt`. They are in `PublicAPI.Shipped.txt` now, as at step 23: the 25 new entries
    in their sorted place, and the six marked `*REMOVED*` (the old constructors of `RepairService`, `WalkerRoles`,
    `FightEngine` and `OncomingThreatInterjection`, the old `BuyThisAsync` of `ShopService` and `VendorPanel`) taken out, as
    nothing has been published. That makes 4468 entries, and every Unshipped file is empty again. The text above counts them,
    and names `Survival.IHopRest` among the role interfaces.
    Deferred live check (step 26): none of its own (no code changed).
    *Step 27, done.* No behaviour changed. `NoMutableStaticsTests` looked only at a field's declared type, so a plain
    `Dictionary` behind `IReadOnlyDictionary` passed. It now reads the value of each static readonly field declared as a
    read-only interface and reports a mutable collection there; it lets through the frozen and immutable types, the `ReadOnly*`
    wrappers, the compiler's lists behind collection expressions and empty arrays (nothing to change), and leaves out open
    generic types, which have no value to read. Over every assembly it found two, both frozen now: `TrapPlacement.Units` and
    `SnapshotRecording.Types` (ordinal, as before). Their public types are the same, and they are only looked up by key, so
    their order does not matter. The test proves itself on a probe with both kinds.
    Deferred live check (step 27): none of its own (a `--record` run still writes its recording: step 22).

70. **Docs site.** `docs/docfx.json`, `toc.yml`, `index.md`, the articles of section 11 and
    `.github/workflows/docs.yml`.
    *Verify:* the workflow publishes to GitHub Pages; `--warningsAsErrors` green.
    *Done.* No behaviour changed. DocFX 2.82.0 is a local tool (`.config/dotnet-tools.json`); locally
    `dotnet docfx docs/docfx.json --warningsAsErrors --serve` builds the site and shows it (after
    `dotnet build analyzers/D2Dotnet.Analyzers -c Release` in a fresh clone: DocFX builds nothing, and warns without it). Getting started, six how-tos, the
    layers, safe points and interrupts, scopes and state, and the five encounters are written from the code as it is; every
    public interface of `D2Dotnet.Automation` names its default and shows an example. Departures, and why:
    - *The samples are a project*, `docs/samples`, and not text in the articles and comments (section 11): one that no longer
      compiles fails the solution's build. `DocsTests` (D2Dotnet.Automation.Windows.Tests) fails on an interface without its
      remarks or example, a region that is missing or shown nowhere, code in an article that is not compiled, and a sample's
      registration that does not resolve.
    - *The how-tos register what exists.* The `Add...<T>` helpers and `AddGoal` of section 4 are not built: a boss tactic is
      added by registering the `BossFighter` with one's list, a town task by an `ITownVisits` with a `TownRoutine` of one's own.
    - *This document is not on the site*: it is the plan, with its history. `docs/explanation` says what came of it.
    - *The csproj files no longer list `PublicAPI.*.txt`* as additional files: the analyzer's package adds them itself, and DocFX
      warned of each twice. `PackageTests` checks that they are not listed, and that they exist.
    - *The metadata is of the four packages of section 11*: `D2Dotnet.Overlay` and `D2Dotnet.Tools`, packages since stages 66 to
      68, are named on the front page and have no API pages.
    Deferred live check: the repository's Pages set once to "GitHub Actions" (Settings, Pages, Source), then, with the branch
    on `main`, the `docs` workflow's deploy job green and the site open at its address; and Getting started's bot built as the
    article says and run against the game: it enters a game, names its profile in the log and walks to its first quest
    (screenshots), and End stops it.

71. **README.** Rewritten show-first (section 11), with the mermaid diagram of section 10.
    *Verify:* the diagram renders on GitHub; every link resolves.
    *Done.* No code changed. The README opens with Getting started's bot, then the diagram, five highlights, the main types, a
    `GameAgent` script and a read-only sample, the SampleBot, and the links. `DocsTests` checks that its code is in the
    compiled samples, that its links to the repository's files resolve, and that its diagram is section 10's and names only
    types, projects and registrations of `src`. Departures, and why:
    - *The sample is not section 4.1's*, whose `AddGoal` and `GoalHost` are not built, but the one that runs today.
    - *Section 10's diagram is redrawn* from the code, laid out to fit GitHub's frame whole (it cuts a taller one) (the `GameAgent`, the entrance, `GameAttachment`, `CurrentGame`, the real
      names of the activities and mobilities), and is in `docs/explanation/layers.md` too, as this document is not on the site.
    - *What the old README told of Reign of the Warlock* is in `docs/memory.md`, and the usage of each part where it was already
      told: `docs/maps.md`, `docs/memory.md`, `src/D2Dotnet/Files/README.md`.
    - *The packages had no README*: `src/Directory.Build.targets` packs `src/PACKAGE.md` as theirs.
    - *d2go's own repository is gone* (404): the credit stays, its link is the fork's that the port was made from.
    `D2Dotnet.Tools` does not pack (NETSDK1146: a .NET tool cannot target net10.0-windows): it is no package, and
    `dotnet run --project src/D2Dotnet.Tools` runs it, as the README says.
    Deferred live check: the link to the site (ffmathy.github.io/d2dotnet), 404 until stage 70's deploy; and the README's bot,
    which is the same check as Getting started's at stage 70.

**Gear and runewords, `behaviour:` commits after stage 71** (the gear investigation of 14 December 2026, her Leaf worn at
level 59 with the runes of a Spirit and an Insight in the stash):
- *A synergy weighs as one.* `SkillTrait.Synergies` (skills.txt's `skill('Fire Bolt'.blvl)`: the points spent only) tells
  `GearEvaluator` which maxed skills only feed an attack: weight 1, not 12. The golden ItemRules changed with it.
- *No wanted base left lying.* `IItemEvaluator.IsBase` makes one as valuable to `DefaultPickupPolicy` as a rare;
  `RunewordPlanner` plans for a dead mercenary as he was last seen in the run, asks for the highest level of the base and its
  runes, and logs each base seen once a game (`LogSeen`).
- *Sockets* (`D2Dotnet.Data.SocketRules`, `RunewordPlan.Route`): a base can have the least of its own `gemsockets` and its
  type's `MaxSockets1` to `3` by item level. The item level is not read, so a plain base counts only when every level of the
  difficulty gives the sockets wanted. Larzuk's reward (`ISocketBases.ForLarzuk`, asked by `RewardsActivity` through
  `ActQuestRoles.SocketBases`) waits for such a base whose runeword is within a tenth of the best a shop's base would make;
  the cube's recipe (`RunewordCrafter.SocketInCubeAsync`) is used at even chances or better, with the better runeword's runes
  left. `ISocketBases.KeepsGem` keeps the recipe's colour from the rejuvenations (`ProfileRestockPlan`, `RestockService`,
  `StashService`), and `CubeUpgrades.NextForSockets` combines it up to one perfect gem, the stash full or not.
- *Shops* (`D2Dotnet.Data.ShopSupply`, `BaseHunter.Round`): the vendor columns after `NightmareUpgrade` and `HellUpgrade` say
  who can have a kind; only they are visited, and one seen with twenty of a kind and never the sockets (`ShopSocketRecord`,
  `shop-sockets.txt`) is not asked for it again. A plain base a shop always has is worth a look's gold, not a round's.
- *A pair of hands* (`GearEvaluator.PairOfHands`, `RunewordPlan.Partner`, `GearWearer.WearPairAsync`): a one-handed weapon and
  a shield she owns weighed together against a two-handed weapon, worn weapon first, the old one back when the shield fails.

Sources: the installed game's tables, https://maxroll.gg/d2/items/sockets (the caps, Larzuk, the cube's rolls) and
https://locbones.github.io/D2R_DataGuide/ (the vendor columns). Deferred live check: the log's "On the ground:", "In ...'s
shop:", "Larzuk's sockets wait:", "Asking ... for a ..." and "the cube gave the ..." lines, each against a screenshot.

**Monsters immune to her one element (2026-12-14).** What a Fire Sorceress meets, read from the game's tables, and what the
build does about it:

- *Nightmare stays fire.* Its required path has the Grand Vizier of Chaos (125) and Baal's first wave (100) immune to fire
  and Lister near it; the Doom Knights (100) can be passed. The numbers worked out for 72 points: fire alone does 3,800 a
  second to Diablo and Baal where Frozen Orb with Fire Ball does 2,000. Akara's reset is one a difficulty, and used.
- *Static Field is cast* (`CharacterProfile.LifeShare`, `LifeShare`, `ShareOfLifeCast`): from where she stands, at a boss in its
  reach or three that resist half her attacks, down to 10 over the difficulty's floor; by the mercenary's side at a boss
  immune to her. Two casts that take nothing, and it is let be for 20 s. Six points of it come before Fire Mastery's 20.
- *The seals are the Sanctuary's errand, not its packs* (`FieldMode.Passing`): the hops are laid round a pack where one lands,
  immune ones counted, and what resists three quarters of her attacks is not stopped for. With no way round it is as before.
- *What is left of a resistance is hers* (`ResistancePierce`, asked through `MonsterQueries.Resistance(player, ...)`): for any class
  and element, a Sunder Charm's 95, then the curse (a fifth of it on what was immune), then her items' "-x% to enemy
  resistance", then a mastery that pierces (a fifth again), never under -100 (https://maxroll.gg/d2/resources/immunities,
  https://maxroll.gg/d2/resources/sundered-charms). The choice of attack, what is immune and what hardly hurts go by it. Not
  counted: Conviction, whose level on a monster is not read; a Sunder Charm has no worth as gear yet (70 to 90 of one's own
  resistance is its price).
- *Two elements in Hell, when allowed* (`Profiles.OrbFireSorceress`, the SampleBot's `--hell-respec`): there one kind of the
  High Council, the Infector, Talic, two of Baal's waves and Lister are immune to fire, and none of them to cold. Off by
  default, as a reset cannot be undone. The choice between the two is the table's (`HitsPerCast`), target by target.

Deferred live check: the log's "StaticField at the ..." lines with the boss's life falling after each, "Round the ... monsters
in sight" in the Sanctuary; and, once allowed, "Respec at Akara" in Hell with Frozen Orbs at the fire immunes after it.

**The Chaos Sanctuary (2026-12-14, after runs 2653 to 2665).** What drove her out of it, or killed her, try after try at
levels 59 to 61, each cause read in the log before it was changed:

- *A curse is not waited out* (`CurseEvasion`, `SurvivalOptions.CurseCrowd`). She hopped off any monster within 14, eight
  times a fight, and stood waiting with none near: 71 hops in five runs, 40 of them from a single monster, and the mana gone
  with no shot fired. Now one hop a curse, out of three or more, to a landing clear of them all (`OutOfThePack.Landing`);
  otherwise she fights. The survival's `CurseMargin` counts whole with a unique or champion about or six monsters, half
  with three, not at all for fewer. The golden fights' "cursed" lines changed for this, and only those.
- *A boss she cannot hurt is her mercenary's* (`MercenaryBossFight`, held by `BossRounds`). The Grand Vizier of Chaos is fire
  enchanted on a class of 75 fire resistance in Nightmare (`superuniques.txt`, `monstats.txt`): immune to fire in every game,
  and Diablo waits for his death. "Left for another game" never ends there. With a profile whose `ImmunityFallback` names the
  mercenary (the Sorceress's does now) and him alive, she fights what she can about the boss, keeps 9 to 18 from him and logs
  his life every 5 s; it is given up when the mercenary dies or takes nothing off him for a minute.
- *The Sanctuary is entered from cleared ground, a side at a time* (`DiabloSealsTactic`, `ChaosSanctuaryProgress`). The seals
  nearest first led through the middle by teleport (32 to 47 monsters in sight), and the seal boss came on top of them. Now a
  portal at the entrance, `FieldMode.Clearing` until the seals are done, and De Seis, the Infector, the Vizier in that order.
  A seal boss a fight leaves alive is gone back to (and named when he stays so) rather than Diablo waited for; a town trip is
  gone on from. Before the Vizier a build he is immune to has its mercenary alive (`NeedTownException`, twice a game).
- *Potions at a key's press* (`DefaultSurvivalPolicy`, `HopRest`, `GearEvaluator.BeltRow`). The inventory's panel holds her
  still: within 8 s of a potion taken from it she was dead or out of the game after 39% of the rejuvenations, 15% of the
  healing and 8% of the mana potions (2,665 runs' logs). Healing, mana and rejuvenation potions are drunk from the belt alone
  (antidotes and thawing potions are carried). The belt is refilled
  before a hop with nothing near, as the walk's own refill does not run on a trip by teleport; and a belt's row weighs 35 of
  life, not 10, so that one of four rows is worn over an affix of 60 life.
- *Levelling by what an area gives* (`AreaDifficultyMemory`, `LevellingActivity`, `TryOutcome.Died`). Two flights at a level took
  an area off the list whatever it gave: at 60 and 61 the River of Flame, the City of the Damned and the Plains of Despair
  went, after trips of 0.5 to 3 million experience, and the Chaos Sanctuary, the hardest, was always first though it gave 0.1
  to 0.7 million. Now a flight after a trip that gave 5% of a level or more does not count (a death always does:
  `TryOutcome.Died`); each trip's experience and time, the way back included (at most 5 minutes of it), are added up for the
  run, and from two trips on an area that gives under 60% a minute of the best one's rate is left for it, with a new game
  when nothing better is left. Mephisto's lair is no place to level.

**Quest rewards (2026-12-14, `behaviour:` commits)**

- *An errand has its own name and tries* (`IQuestActivity.IsErrand`). The rewards, the waypoints, the way on and Akara's respec
  went under the id of the quest they go with: `--plan` listed "Act4TerrorsEnd" four times, "to do" beside "done", and a
  failed trip for a waypoint counted as a beating by Diablo. Now "Act4Rewards", "Act4Waypoints", "Act4ToHarrogath",
  "Act3HellGate", "Act1Respec": their own hard tries, and no boss level of the quest's. The parts of one quest (Khalim's, the
  staff's) are no errands: their tries count together as before. The golden list says so of each errand ("not waiting for the
  guide's level"), and nothing else in it changed.
- *Her own weapon back after a quest's* (`IWeaponSwap.WearOldWeaponAsync` says whether it is, `EquipmentService`). Run 2617: the
  clicks at the Compelling Orb failed, the weapon was forgotten all the same, a Cloudy Sphere picked up went into her empty
  hand, and "another weapon in hand" let her walk the Durance of Hate with it for two and a half minutes, her staff in the
  inventory. The weapon is now forgotten only once one of hers is in hand; while it is remembered and carried it is worn
  whatever is in hand; the goal runner's preparation wears it before anything else is begun, in the field too; the town's
  chore asks the `EquipmentService`, so it is the one remembered, after the forge as after the orb; and a new game forgets it
  (its unit id is another item's there). The will or the hammer is left lying only once its quest is done.
- *An object that takes more than one blow is struck blow after blow* (`IObjectUse.StrikeObjectAsync`). The orb gives way at the
  second hit and the forge at the third once the stone is set and it stands open (D2MOO, the classic game rebuilt:
  [A3Q5.cpp](https://github.com/ThePhrozenKeep/D2MOO/blob/master/source/D2Game/src/QUESTS/ACT3/A3Q5.cpp) `nHits < 2`,
  [A4Q3.cpp](https://github.com/ThePhrozenKeep/D2MOO/blob/master/source/D2Game/src/QUESTS/ACT4/A4Q3.cpp) `nHits <= 2`; Reign
  of the Warlock's logs agree with the counts). `UseObjectAsync` waited four seconds after each click for what only the
  last does and then walked to another side, and the quests waited 1.5 s more: 11 s at the forge in run 2662, 13 s at the orb
  in run 2617. Now the next click goes as soon as her own blow is over, from the same spot; only a click that did not land
  moves her; each blow is logged with its time, her mode and the object's.
- *A quest boss's drop is picked up where he fell before she goes anywhere* (`BossLoot`, `QuestServices.KillBossAsync` and
  `KillUnitAsync`). Andariel, Duriel, Mephisto, Diablo and Baal roll a better treasure class the first time
  (`TreasureClassQuest` of [monstats](https://raw.githubusercontent.com/blizzhackers/d2data/master/json/monstats.json)), and
  Radament, Izual, the Summoner and Nihlathak their own; yet the clear-area quests, Duriel's, Mephisto's at the moat and
  Baal's took nothing (Izual dead at 02:28:14 in run 2649, the portal home at 02:28:17), and the others looked about her, not him.
  Now the body is waited for, what is about him fought, and what lies within 30 of where he fell taken: "Looted Izual: 3
  things taken (...)". Until then it is owed (`OwedLoot`): after a trip to town the `ActivityPreparation` goes back for it before
  anything else, twice at most; a new game forgets it with a line. The fixed 2 and 3 s after the last three acts' bosses end
  as soon as the quest log counts the kill.
- *The Hellforge's reward is safe against what comes between.* She was drawn off by monsters, a full bag or a fight while the
  souls rose, and nothing sent her back (run 2662). Before the first blow the monsters within 30 are fought, her mana topped
  up and room made for a rune and four gems; below 60% life she heals in town first, with the hammer and the stone as they
  are. The stone set on the forge is seen (its mode is opened), so the second try in a game no longer stops at "Cain gave no
  Mephisto's Soulstone". From the last blow the reward is owed like a boss's drop; she fights while it is waited for, and a
  rune that lay there before is not taken for it. Once a difficulty: next seen live in Hell.
- *Rewards given on an anvil are not talked for* (`QuestRewards.IsGivenOnAnAnvil`): Charsi's imbue, Larzuk's sockets and Anya's
  name are taken by the `RewardsActivity` alone; the round of the givers talked to Larzuk and Anya eleven times in run 1059
  with the reward waiting after each. Room is made before the talks that hand something over, three cells for Qual-Kehk's
  Tal, Ral and Ort, two by two for Malah's scroll ([misc.json](https://raw.githubusercontent.com/blizzhackers/d2data/master/json/misc.json));
  what came is told, and picked up when it lies at her feet.
- *One line at each start says what is still owed* (`QuestRewards.Line`): "Rewards waiting: Charsi's imbue (needs a plain item
  without sockets)" or "Rewards waiting: none", with what waited when she was last in each other difficulty
  (`rewards-waiting-<character>[-<difficulty>].txt`). The panel has the same, by the event `RewardsWaiting`, while any waits.
**Charsi's imbue gets its item** (`IImbueBases`, default `ImbueBases`). While Tools of the Trade waits for its reward one plain item (normal or superior, no sockets, wearable now, no runeword's base) is picked up, kept from the sale and bought, for her head, hands, waist or feet: a circlet first, else the two slots whose worn items are worth least to her; a belt only with four rows; nothing where she wears a runeword, never her weapon. `BaseHunter` buys it only in shops it looks over anyway; `RewardsActivity` is open for Charsi only with such an item, so there is no trip without one. No shop sells a plain exceptional glove, boot or belt (armor.txt's vendor columns and `NightmareUpgrade`: Light Gauntlets and their like are the best in Nightmare). Rules: https://www.theamazonbasin.com/wiki/index.php/Tools_of_the_Trade (the item level is the character's plus four, whatever the base's).

**Towns, gold and the time they cost (2026-12-14, `behaviour:` commits; causes read in the logs of runs 25 to 2676)**

- *Buying* (`PurchasePace`, `BeltFill`, `VendorPanel.BuyFillAsync`). Shift and a right click fill the belt or a tome in one purchase
  ([controls](https://classic.battle.net/diablo2exp/basics/controls.shtml)); the half second the game wants between two
  purchases is kept across every kind and shop, and no longer slept after the last.
- *The panels* (`ClockPolls`, `VendorPanel.ShownAsync`, `CloseDialogAsync`). The cube, the shops and the talks go on as soon as the
  game shows what was waited for; the old sleeps are the limits. Fixed waits stay where memory tells nothing (the menus' keys,
  the gold dialog).
- *Gold* (`GoldService.DepositOver`, `Movement(carried, personal, shared)`, `BringWithinReachAsync`). Vendors draw on the personal
  stash tab but not on the shared ones ([forum](https://us.forums.blizzard.com/en/d2r/t/shared-stash-gold/15461)): gold goes
  into the stash over 25,000 carried, and comes out of the shared pages only when the rest is short.
- *The mercenary* (`TownNpcSet.Reviver`, `MercenaryDeathRecord`, `MercenaryTender`). Tyrael brings him back in Act 4
  ([Maxroll](https://maxroll.gg/d2/resources/mercenary)); his death is remembered over a restart
  (`mercenary-dead-<character>[-<difficulty>].txt`) and logged with his last life readings, the monsters round him and his last potion.
- *Selling trips* (`SellPolicy.WorthSelling`, `TownTripCheck.Selling`, `WorthATrip`). About one in five of 82 brought nothing: now
  none is made unless the loot carried brings about 1,300 gold, by the median price of its quality in 886 sales (125 plain, 1,500
  magic, 4,500 rare and better); for a runeword's base anything that sells will do.
  (Checked again the same day:) nor for a unique or a set item, which does not come again, and the treasures she carries
  go into the stash on the trip (`TownTaskNames.StoreTreasures` in `TownVisitProfile.Selling`), room made as by a sale.
- *Identifying* (`IdentifyService.ByTome`). Up to six finds are read with the tome when it has the scrolls and Cain is not within 8.
- *Rounds of the shops for bases* (`BaseHuntPatience`). A round that bought nothing is made again for the same bases after half an
  hour, then an hour, up to eight; at once when a base not asked for is wanted (`base-hunt-rounds-<character>[-<difficulty>].txt`).
- *A drop* is clicked once the cast of her teleport is over, and again at once when she stands idle (`LootCollector`).
- *The panel* names each step of a visit (`TownTaskWords`, `TownStep.Doing`).
- *Times in the log* (`SpentTime`, `IdleTotals`, `PhaseTimes`). A "Slow" line tells its own time and names the fights and trips
  inside it apart; every ten minutes of idling one line adds the idle stretches up by cause; each new game and each arrival in an
  area tells its phases.

**The fixes above checked again (2026-12-14, `behaviour:` commit)**

- *A quest's weapon over a new game* (`EquipmentService.ForgetGame`). The unit id is forgotten, not that a weapon of hers is owed:
  with the id gone nothing asked for it, and she would have fought on with Khalim's Will or the hammer in her hand.
- *Her mercenary out of sight* (`MercenaryBossFight`). He is taken for dead when his body is seen, or after three seconds without
  him: he comes after her a moment later than her hop.
- *His death record* (`MercenaryDeathRecord`). Only a death is believed: one who died in the field before a restart reads alive in it.
- *Rounds of the shops* (`BaseHuntPatience`). All that was asked for since the last purchase is kept, so two lists taking turns are
  not new each time.

### 12.3 Order and parallel work

Stages 1-16 run strictly in order. In phase D, 21 and 22 can run beside 20. In phase E, the town stages (37-39)
can run beside navigation (28-33) and combat (34-36), since they touch different partial files. Phase F's class
stages (45-50) are independent of each other once 44 is done. Phase G needs phase E and stage 40.

## 13. What changed from the proposals

The layered proposal is the base. These are the fixes and grafts, each answering a judge's finding:

| Finding | Resolution here |
|---------|-----------------|
| Tick guards inside `IGameState.Refresh()` make a read drink, throw and take screenshots | `IGameState` is pure; the reactions are `IHeartbeat.Beat()` at named safe points (principle 2, section 7.1) |
| About 50 interfaces, several with one implementation | Principle 6 prunes them to about 40 roles; `IGoldPolicy`, `IRepairPolicy`, `IShoppingPolicy`, `IArrivalPolicy`, `IPortalReturnPolicy`, `IOwnMissileFilter` and `IProgressionStrategy` are options records, constants beside their rule or profile data (section 5.8) |
| One encounter spread over three namespaces | Act-specific boss tactics live with their act's quests (section 3.2), plus a docs article per encounter |
| Exceptions as control flow; "no catch-alls" not enforced | Kept for fidelity; `NoSwallowedInterruptsTests` enforces it (principle 11) |
| Overlapping "what runs next" abstractions | One `IGoal` lists candidates and one `IActivitySelector` picks; level and funds are inputs to the selector; the next difficulty is the goal's last candidate |
| When profile roles are resolved (the class is known only in game) | A game scope opened after reading the class, with her context and profile, which the roles ask for each time; `ValidateScopes` (section 7.3) |
| Role members took `MainPlayer` or Bot-shaped parameters | One context parameter per member (section 5) |
| Seven class profiles at once, untested; melee never ran live | One class per stage, the Paladin first (melee proven), `[Preview]` until a live run (stages 44-50) |
| The input stack moved and changed in one stage | Verbatim move (17), then targeting (18), then the hook leak (19) |
| `_newGameForRoute`'s lifetime changed during a move | Kept once per process; any change is its own commit (section 8.1) |
| The async conversion merged with moving the quests | Behaviour moves first; async per namespace afterwards (60-64), with one documented bridge |
| Caching across calls enabled on the Idle log alone | The generation also moves on every clock wait, so a cached read is never older than the last input or pause (section 5.1) |
| Nothing enforced that every wait goes through the clock | `BannedApiAnalyzers` ban `Thread.Sleep`/`Task.Delay` (stage 15) and the real-input APIs (stage 4); the watchdog reports heartbeat gaps |
| SkillTraits claimed identical with no proof | `SkillTraitsTests` against Combat.cs's tables (stage 12) |
| Supervisor: a parallel reflex thread, a second input writer | Rejected (section 7.2); its safe points and interjections are kept |
| Supervisor: four nested DI lifetimes and an activity scope | One game scope, of her context and profile only; character state in a singleton or the store; per-call state as plain objects (section 7.3) |
| Supervisor: screen search allowed with the hook in | `ScreenSearchTargeter` only without a hook, tested (stage 18) |
| Supervisor: a utility selector to reproduce a fixed order | `PriorityActivitySelector`, the only one built; another is an `IActivitySelector` of one's own |
| Supervisor: `AppliesTo(CombatStyle)` too coarse | `AppliesTo(CharacterProfile)` |
| Incremental: the god class under a new name, an `InternalsVisibleTo` bridge | The partial-file split is only stage 5; moves go to public library types behind seam interfaces; no bridge into the SampleBot |
| Incremental: no per-game scope, so unit-id sets leak across games | Cleared on entering a new game by the `IGameLifecycleHandler`s, `OldGameForgotten` among them (section 8.3) |
| Incremental: a synchronous public API | Async with `CancellationToken` on every public action by stage 64 |

Grafted from the supervisor proposal: interjections (never nested), `IGameClock` as the single wait and safe point,
the banned-API analyzer, shadow mode, static forwarders early on, a reason string on every choice, `QuestSteps`,
`IFundsRequests`, `IImmunityPolicy`, the `Trapper` and `Stationary` combat kinds, `IMobility.CanCrossHiddenWalls`,
and the user-facing DI sample. Grafted from the incremental proposal: an interface only where a requirement needs
one, the partial-file split before any extraction, known bugs fixed one per commit with live proof, and a
`GameAgent` shaped by what the quests actually call on `Bot`.

