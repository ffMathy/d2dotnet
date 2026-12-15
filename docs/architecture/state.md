# 8. State

Rule: no mutable static anywhere (enforced by `NoMutableStaticsTests` from stage 69). Each piece of state in the
map's lists gets one lifetime.

## 8.1 Process singletons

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
| The input hook's guard | `InputHook` singleton; stays installed between runs as .claude/rules requires |
| `Bot._newGameForRoute` (once per process, never reset; critic) | **kept once per process**: a `NewGameFallbackBudget` singleton. Making it per game would change behaviour during a move; if wanted, it is a separate `behaviour:` commit |
| `Bot.Healers`, `BossLairs`, `HitAndRun`, `ActBosses` (4177-4198), `QuestRunner.Quests` (Quests.cs:365) | `FrozenSet`/`IReadOnlyList` data: `TownNpcs`, `Acts`, `RetreatOptions.HitAndRunAreas`, `QuestCatalog` |

## 8.2 Character state (outlives a game)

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

## 8.3 The game's (cleared on entering a new one; unit ids are only valid within one game)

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
