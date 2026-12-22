---
paths:
  - "src/**"
  - "tests/**"
  - "docs/samples/**"
---

# Roles: their members, how they are registered and replaced

## A role's members

- One context parameter per method (`FightContext`, `MoveContext`, `TownContext`...), so a parameter can be added later
  without breaking implementations.
- Async members return `Task`/`ValueTask` and take `CancellationToken cancellationToken = default` last. CPU-only decisions
  (pathing, scoring, choosing) are synchronous.
- A public interface has `<summary>`, `<remarks>` naming its default, and `<example><code source="..." region="Name"/></example>`
  pointing at a region of the same name in `docs/samples/Roles` (`DocsTests`).

## Roles and commands

A role is an interface only where behaviour differs by class or build, or a user swaps a strategy (`IMobility`,
`IAttackStrategy`, `IFightTactic`, `ISurvivalPolicy`, `ITargetSelector`...). An action is a command, not a role: no
`I...` interface and no service class around one that only sends it (`actions-as-commands.md`). A user changes an
action by replacing what its handler takes, or by decorating `IMessageBus`.

## How a user replaces a role (registered before `AddD2Automation`, whose registrations are all `TryAdd`)

- **By its interface**: every role interface the library implements is registered (`RoleRegistrationTests`) and reaches
  every consumer. A role made only as a capability of another (`IBeltUse` of the restock plan, `IKeysBeside` of the input)
  or a command's marker is listed as an exemption in that test, with why.
- **By its interface, in part**: a few services use more of a class than its interface (the `Walker`, the `Traveler`, the
  evaluator...); replacing the interface leaves those on the library's own.
- **By its concrete type**: the class registered first, made with one's own parts; the interfaces are aliases of that
  instance. Services without a role interface (`StashService`, `SellPolicy`, `MonsterQueries`...) and options records have
  only this way.
- **As a list**: the mobilities (`IReadOnlyList<IMobility>`) and the new-game handlers (`IReadOnlyList<IGameLifecycleHandler>`)
  are one registration each, replaced whole; an activity joins the goal as a `PlacedActivity`; the goal is an `IGoal`.
- **Fixed lists inside a registration** (the walk's interjections, the stuck handlers, the travel legs, the warp obstacles,
  the fight tactics, the attack's tactics, the boss tactics, the heartbeat's guards, the interrupt handlers, a visit's town
  tasks): another list means registering the class that holds it (`Walker`, `Traveler`, `WarpTraveler`, `FightEngine`,
  `SkillTableAttack`, `BossFighter`, `Heartbeat`, `GoalRunner`, `TownRoutine`).

## Options records, not interfaces

A number worth tuning is a default in an options record with the comment it was learned from: `SurvivalOptions`,
`RetreatOptions`, `ArrivalOptions`, `TeleportOptions`, `StuckWatchdogOptions`, `ClockOptions`, `ProofTrailOptions`,
`ThreatOptions`, `CrowdBlastOptions`... An options record becomes an interface only when a second implementation appears.
Numbers nobody needs another value of stay constants beside their rule (`Kite`, `AvoidRetaliation`, `GoldService`,
`RepairService`, `GearShopper`, `TownTripCheck`).

## Roles that stayed classes (one implementation each)

`CharacterBuild` and `PointSpender` (behind `IPointSpender`), `MercenaryService`, `KeepPolicy`, `SellPolicy`, `RunewordPlanner`,
`Retreat` (with `RetreatOptions`), `DeathRecovery`, `RewardsActivity`, `WorldGrid` (behind `IPlayerGrid`, `IWalkableGround`).
The engagement on the way is the `Walker`'s: nothing fought while the character can teleport, else the interjections.
