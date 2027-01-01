---
paths:
  - "src/**"
  - "tests/**"
  - "docs/samples/**"
---

# Projects and layers: what goes where

## Projects

| Project | Depends on | Holds |
|---|---|---|
| `src/D2Dotnet` (net10.0, packed) | nothing | Facts only: the game's data and tables, memory reading, maps, pure rules (`ItemGrid`, `TownNpcs`, `CubeRecipes`, `SkillTraits`, `MonsterTraits`, `RunewordCatalog`, `Hirelings`...). No third-party dependency, AOT-safe. |
| `src/D2Dotnet.Automation` (net10.0, packed) | D2Dotnet, Logging.Abstractions, WolverineFx (the bus: `actions-as-commands.md`) | The five layers, every role and its default, the profiles of the 8 classes, the quests of the 5 acts. OS-neutral: input only through `IGameInput`/`IUnitTargeter`/`IInputHook`, so it builds and tests on Linux. |
| `src/D2Dotnet.Automation.Windows` (net10.0-windows) | Automation, DI.Abstractions | The only Win32 input code: `InputHook`, `WindowMessageInput`, `HoveredUnitOverride`, `MemoryUnitTargeter`, `ScreenSearchTargeter`, `GameWindow`, `GameScreenshots`, `EndKey` and `KeepAwake` (the `IHotkey`s), `GameAttachment` (`AddAttachedGame`), `ProcessMemoryWriter`, `ProcessTuning`. |
| `src/D2Dotnet.Extensions.DependencyInjection` | Automation, DI, Logging, WolverineFx (the bus) | `AddD2Dotnet`, `AddD2Automation` (every role, all `TryAdd`), `AddCharacterProfile(s)`, `GameScopeFactory`, `CurrentGame`, `AddRunLog`, `AddGameEntrance`, `AddGameWatchers`, `AddProofTrail`, `AddCommands`/`StartCommandsAsync`. |
| `src/D2Dotnet.Overlay` (WinForms) | Automation, Automation.Windows | The layered overlay window, `OverlayRenderer`, `IOverlayContributor`s fed by `IAutomationEvents`; the minimap, one of the contributors, in the top right corner (`Minimap`: `MinimapComposer`, `MinimapRenderer`). |
| `src/D2Dotnet.Tools` (not packed) | Automation, Automation.Windows | The diagnostic commands (`data`, `map`, `probe`, `re`, `run`), run from the repository. |
| `src/SampleBot` (Exe, not packed) | all, + Hosting | The composition root, `BotOptions`, `GoalHost`, its choices (`SampleBotServices`), and nothing else (`SampleBotServicesTests`, `GenericHostTests`). |
| `tests/D2Dotnet.Tests` | | The library's tests; `NoRealInputTests` scans all of `src`. Its `Maps` oracles are slow. |
| `tests/D2Dotnet.Automation.Tests` (also Linux CI) | Automation, DI | Everything without Windows: roles over fakes, quests, goals, golden tests, the architecture tests (`LayeringTests`, `NoSwallowedInterruptsTests`, `OneWaitPrimitiveTests`, `AsyncAllTheWayTests`, `RoleRegistrationTests`); the golden files (`Golden/`). |
| `tests/D2Dotnet.Automation.Windows.Tests` | the packages | The whole provider's golden tests, the class profiles', the input stack, the overlay, the tools, `DocsTests`. |
| `tests/SampleBot.Tests` | the SampleBot | Its options, host and choices, its composition root resolved whole, `NoMutableStaticsTests`. |

New projects sit beside `src/D2Dotnet`, never inside it. The game's provider is built in `GoalHost`, not by the host:
which input is registered depends on whether the hook went in.

## The layers' namespaces in D2Dotnet.Automation

- **World (L1)**: `IGameState` (pure reads), `IHeartbeat` + `IHeartbeatGuard`, `HeartbeatPlayer`, `IGameClock`, `WorldGrid`,
  `IActMap`, `IWaypointRegistry`, `ThreatTracker`, `TargetBlacklist`, `MonsterQueries`.
- **Steps (L2)**: `IGameInput`, `IUnitTargeter`, `IUnitClicks`, `IScreenAim`, `IInputHook`, `ISkillCaster`, `ISkillHotkeys`; the
  panels (`GameUi`, `InventoryPanel`, `StashPanel`, `VendorPanel`, `WaypointPanel`, `CubePanel`, `NpcDialog`...); the
  step scope (`Routines.StepScope`) and the commands' markers and middleware (`Commands`).
- **Actions (L3)**: `Movement` (`IMobility`s, `IMovement`, `TeleportPlanner`), `Navigation` (`ITraveler`, `IWalker`,
  `IInterjection`, `IStuckHandler`, `WarpTraveler`, `DoorService`, `LevelExplorer`), `Interaction` (`ObjectInteractor`,
  `NpcInteractor`, `LootCollector`, `ShrineUser`, `Cinematics`), `Combat` (`FightEngine` + `IFightTactic` in `Tactics/`,
  `IAttackStrategy`, `ITargetSelector`, `IPositioning`, `CastReach`, `BossFighter` + `IBossTactic`, `AreaClearer`), `Survival`
  (`ISurvivalPolicy`, `SurvivalCheck`, `PotionDrinker`, `Retreat`, `DeathRecovery`), `Town` (`StashService`, `ShopService`,
  `MercenaryService`, `RestockService`, `TownTripCheck`...), `Items` (`IItemEvaluator`, `KeepPolicy`, `SellPolicy`,
  `RunewordPlanner`, `IOutfits`, `InventoryKeeper`, `Packing`), `Session` (`GameSessionManager`, `GameEntrance`,
  `IGameLifecycleHandler`), `Build` (`CharacterBuild`, `PointSpender`).
- **Activities (L4)**: `IActivity`, `TownRoutine` + `ITownTask`, `LevellingActivity`, `RespecActivity`, `RewardsActivity`...;
  `Quests` (`QuestActivity`, `QuestSteps`, `QuestCatalog`, `Act1`..`Act5`); `Farming` (`BossRun`, `GoldFarmRun`, `FundsRequests`).
- **Goals (L5)**: `IGoal`, `PlacedActivity`, `GoalRunner`, `QuestRunner`, `IActivitySelector` (`PriorityActivitySelector`),
  `IInterruptHandler`, `IRequiredLevelPolicy`, `Goals.CompleteEachDifficulty`/`CompleteGame`/`CompleteAct`/`ReachLevel`/`ObtainRuneword`/`Only`.
- **For all**: `Characters` (`CharacterProfile` and its parts, `Profiles`, `ICharacterProfileProvider`, `CharacterContext`),
  `Diagnostics` (`IAutomationEvents`, `IActivityReporter`, the watchers, `ProofTrail`), `Learned` (what the bot
  learns while it runs, in memory only). `GameAgent` is the plain-await facade for scripts.

## Encounters stay together

Generic boss tactics (`PlainBossTactic`, `PortalFirstBossTactic`) live in `Combat` beside the `BossFighter`. A tactic for one
encounter (`MephistoMoatTactic`, `CouncilTactic`, `DiabloSealsTactic`, `AncientsTactic`, `BaalWavesTactic`) lives in its
act's quest folder beside the quest that uses it, implements L3's `IBossTactic` and joins L3's list: a plugin, not an
upward call.

## The goal and the run

The goal lists candidates and one `IActivitySelector` picks, with a reason; levelling and funds are inputs to the
selector; the next difficulty is the goal's last candidate. `ActivityPreparation` does what comes before each activity
(heal, spend points, bind skills, rewards, books, the town visit). The SampleBot's goal is each difficulty in turn
(`CompleteEachDifficulty`, every quest, side quests included, with its `PlacedActivity` extras: gold farming first when
broke, the Countess runs after Akara's respec).
