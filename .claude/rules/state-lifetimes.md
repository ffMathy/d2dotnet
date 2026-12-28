---
paths:
  - "src/**"
  - "tests/**"
---

# State: every piece has one lifetime

No mutable static anywhere (`NoMutableStaticsTests`: no static field that is not readonly, no static readonly mutable
collection). Each piece of state is one of four kinds; pick it before adding a field.

- **The process's** (a singleton): the reporter (`ActivityReporter`, its reasons under its own lock), `InputStats` (owned by
  `InstrumentedGameInput`, Interlocked counters), the overlay's contributors, learned clicks (`LearnedClicks`), socket
  counts (`KnownSockets`), the stash's layout (`StashLayout`), offsets (`GameOffsets.Of`: known per build, else scanned), `ProcessTuning` (owned by the
  host), the input hook (installed once; its guard stays between runs), the new-game fallback budget (once per process, on
  purpose). Fixed data is `FrozenSet`/`IReadOnlyList` (`TownNpcs`, `Acts`, `RetreatOptions.HitAndRunAreas`, `QuestCatalog`).
- **The character's** (outlives a game): kept in a singleton keyed by their name (`PerCharacter`), and difficulty where it
  matters. Nothing of it survives a restart, so nothing may depend on it doing so: what must be known at a start is read from the
  game (`GameReader.ReadSave`: quests, waypoints, Akara's reset, the mercenary, of every difficulty; the items, the panels). Here:
  the corpse to recover, areas too hard to level in, what was fought and how it went, the town tasks' timers (base hunts, repairs, hires), funds requests (`IFundsRequests`),
  the retry escalation of a quest, the weapon to put back (`WieldScope`), refused gear (`RefusedGear`,
  by fingerprint). Times through `TimeProvider`.
- **The game's** (cleared on entering a new game: unit ids are valid only within one): kept by a singleton and cleared by an
  `IGameLifecycleHandler`: refusals by the mercenary, the visit's state (`TownVisitState`), given-up targets
  (`TargetBlacklist`), the portal (`PortalTracker`: every new-game path clears it), avoided areas (`Retreat`), bad landings
  (`TeleportPlanner`), failed warps and seams (`NavigationMemory`), the act map (`ActMapCache`, keyed by seed, difficulty and
  act), monster stillness (`MonsterMotionTracker`), where each was last seen (`MonsterSightings`), potion timing (`PotionDrinker`, `VitalsHistory`), the Chaos Sanctuary's
  seals (`ChaosSanctuaryProgress`), Baal's waves (`BaalWavesTactic`).
- **One call's**: a plain object made by the call (`WalkSession`, `FightSession`, `MoveContext`, a visit's `ToSell` list).

Only their `CharacterContext` and profile live in the game's DI scope (`flow-and-interrupts.md`).
