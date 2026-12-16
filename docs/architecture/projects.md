# 3. Projects and namespaces

## 3.1 Projects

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

## 3.2 The layers and their namespaces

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
├── Interaction      L3  ObjectInteractor (IObjectUse + IObjectTouch), NpcInteractor (INpcTalk), LootCollector + IPickupPolicy,
│                        ShrineUser, Cinematics
├── Combat           L3  FightEngine + IFightTactic (files in Tactics/), IAttackStrategy, ITargetSelector, IPositioning,
│                        IImmunityPolicy, IBuffStrategy, ISummonStrategy, HazardService (its costs in every path), BossFighter + IBossTactic,
│                        AreaClearer, SkillMana, SkillKeyBinder
├── Survival         L3  ISurvivalPolicy, SurvivalCheck, PotionDrinker, FieldUpkeep, MercenaryTender, BeltRefiller, Retreat,
│                        DeathRecovery, CorpseRecovery, CorpsePickup
├── Town             L3  TownPortalService, PortalTracker, ShopService, StashService, GoldService, RepairService,
│                        IdentifyService, MercenaryService, RestockService + IRestockPlan, HoradricCube, CubeUpgrades,
│                        TownHealer, TownSeller, GearShopper, BeltStocker, TownTripCheck, TownVisitEnds
├── Items            L3  IItemEvaluator (GearEvaluator), KeepPolicy, SellPolicy, IStashPolicy, RunewordPlanner, RunewordCrafter,
│                        BaseHunter, EquipmentService (+ WieldScope), GearWearer, IOutfits (OutfitPlanner), QuestWeapons, InventoryKeeper, InventoryPacker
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
