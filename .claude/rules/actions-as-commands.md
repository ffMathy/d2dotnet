---
paths:
  - "src/**"
  - "tests/**"
  - "docs/samples/**"
---

# Actions as commands on a bus; cross-cutting work as middleware

The user, 18 December 2026: "go more back to the way of having services, but the atomic reusable parts like walking,
selling, making space could turn into Wolverine commands and queries, with middlewares that handle cross-cutting concerns
based on interfaces of the commands." Adopted, and done: the six stages below are in, and the routines are gone.

## Three kinds of code, one shape each

- **Service**: knowledge and state; reads the game, remembers, decides. A plain DI class (`WishList`, `SellPolicy`, the
  pathfinder, the skill tables).
- **Command**: an action a player would name that takes game time (100 ms or more): `WalkTo`, `TeleportTo`,
  `TakePortalHome`, `OpenStash`, `StoreItem`, `SellLoot`, `BuyPotions`, `MakeRoom`, `PickUp`, `TalkTo`, `FightMonster`,
  `ClearAround`. A record, its handler a static class beside it (`OpenStashHandler.Handle(command, service, ct)`), sent
  through Wolverine's own `IMessageBus.InvokeAsync`/`InvokeAsync<T>`. No mediator-agnostic layer of ours: the user, 18
  December 2026, "We don't want to be mediator agnostic. It's okay to depend on wolverines direct types." So
  `D2Dotnet.Automation` references WolverineFx, and its middleware, policies and attributes are Wolverine's (our
  `ICommands`, `SendOr`/`SendOrDo`, `Done` and the bus's wrapper are deleted).
- **Query**: a decision with its reason and no input to the game (`ChooseTarget`, `WhereToLand`, `WhatToSell`).
- One click, one key or one read stays a method. **Fight tactics stay strategy roles**: they run every tick; a bus per
  tick buys nothing. Roles that differ by class (`IMobility`, `IAttackStrategy`, `IFightTactic`, `ISurvivalPolicy`) stay DI
  services that handlers call, so a user still swaps behaviour by replacing the role, not the handler.

## One shape per action

- **An action with no knowledge or state of its own is only its command**: the record, and a static handler beside it that
  does the work, its dependencies taken as the handler's parameters (Wolverine resolves them from the container). No
  service class, no role interface around it: callers send it (`await bus.InvokeAsync(new HealInTown(90), ct)`,
  `await bus.InvokeAsync<bool>(new TakePortalHome(why), ct)`). Healing in town is the first (the user, 18 December 2026,
  of `TownHealer` beside its command: "shouldn't the town healer class then also disappear? What does it add?" Nothing:
  its dependencies are the handler's parameters, a user replaces the handler's dependencies or decorates `IMessageBus`, a test runs the real bus).
- **A service with knowledge or state** (`StashService`'s layout, `TownPortalService`'s portal tracker, `WishList`, the
  pathfinder) keeps it, and its actions are commands whose handlers take the service as a parameter. Its public methods
  are reads and decisions; the actions are sent, not called.
- No `Routine` twin, no public `...Core` twin, no `StrongBox` result: the handler returns the result, always as a `Task`
  or `Task<T>` (Wolverine finds no handler for a synchronous one that returns a value, as it takes that for a message to
  send on).
- The library always registers the bus (`AddD2Automation` calls `AddCommands`), as Wolverine's own `MessageBus` over its
  runtime, a singleton (Wolverine registers `IMessageBus` per scope; the game's roles are singletons). The host starts it
  once with `StartCommandsAsync` before the first command (`GoalHost`; `TestHost.Over` in the tests), and a provider that
  made it is disposed with `await using` (Wolverine's runtime is disposed only asynchronously). Tests send through the
  real bus (startup cost does not matter: the user, 18 December 2026), or Wolverine's `TestMessageContext` where a test
  only checks what was sent. There is no run-without-a-bus fallback.
- A caller that orchestrates (an activity, a quest, a town task) takes `IMessageBus` and sends.
- **Replacing an action** is a decorator of `IMessageBus` registered before `AddD2Automation`, or replacing what its
  handler takes (the rule for roles that differ by class, below, is unchanged).

## Queries

- A query is a decision with its reason that sends no input to the game and takes no game time: a record naming what
  is asked (`WhatToSell`, `ChooseTarget`, `WhereToLand`), its handler beside it returning `Task<T>` of an answer that
  carries the reason in a player's words, asked through the same `IMessageBus.InvokeAsync<T>`.
- A query is made where the decision is used by more than one action or is worth showing on its own (the panel, the
  log, a golden test over recorded moments); a decision asked in one place only stays a pure method of its service.
- Queries carry no action markers (`ITellsPanel`, `IInTown`, `ILeavesTidy`...): they must never act. A decision asked
  every fight tick stays a method, as tactics do: a bus per tick buys nothing.

## Removing the thin wrappers

As each action becomes a command, the class around it is weighed: a method that only sends the command goes, and its
callers send it; a class left with no state, no knowledge and no reads of its own goes whole, its role interface with
it (named in `docs/migration-2.0.md`). What stays is a service with knowledge or state, its reads and decisions public,
its actions commands.

## Cross-cutting work is middleware, chosen by a marker on the command

A command declares what it needs by marker interfaces; middleware written once does it the same way every time. Never
hand-write in an action what a marker covers.

| Marker | Done around it | Where |
|---|---|---|
| `ITellsPanel` (`Doing`, in a player's words) | the panel's task opened before, closed in `Finally` | `CommandMiddleware.TaskTree` |
| `ITimed` (`Budget`) | "Slow: ... took N ms (budget M)" in the log | `CommandMiddleware.Timing` |
| `IInTown` / `IOutOfTown` | refused at once with the reason (`CommandRefusedException`) when she is not where it needs her | `CommandMiddleware.InTownOnly` / `OutOfTownOnly` |
| `IProven` (`Moment`) | a key moment (a screenshot) when it starts and when it is over | `CommandMiddleware.Proof` |
| `ILeavesTidy` | her cursor emptied and the panels closed when it ends, however it ends | `Items.TidyMiddleware` |
| `INeedsStash` | the stash opened before; refused (`CommandRefusedException`) when it will not open | `Town.StashMiddleware` |
| `IBreakable<T>` (`BreakOff`, `BrokenOff`) | its own run of the step scope: every checkpoint inside asks the rule, and a break-off ends it with `BrokenOff(why)` | its handler, through `StepScope.RunForAsync` (Wolverine's middleware has no "around" that can catch and return) |
| `IRetried` (`MostAttempts`, `Taken(result)`) | run again until the result shows the game took it, at most so many times | an `After` middleware throws `NotTakenException`; Wolverine's own retry policy repeats it inline (its docs: `InvokeAsync` applies Retry and Retry with Cooldown) |

Middleware never catches an `AutomationInterruptedException`: it passes through untouched to the `IInterruptHandler`s
(`CommandsTests`). Handlers run inline in the caller's flow (`InvokeAsync`), so the step scope's `AsyncLocal` flows in.

## What stays of the step scope

Middleware wraps a whole command and cannot stop a walk between two strides, so the ambient checkpoint stays
(`StepScope.MarkAsync`, throwing `StepBrokenOffException`), with the run that gives a break-off (`RunAsync`, `RunForAsync`,
`StepAsync` for one step) and the tree's open and close (`using (steps.Task("..."))`). Gone at stage 6, and never brought
back: `Routine`, `RoutineRunner`, the combinators (`Do`, `Then`, `Each`, `Until`, `Under`, `Catching`), `PullAsync`,
`Offer`, `IBetweenSteps`, the `...Steps` twin interfaces, the `...Core` twins and their `StrongBox` results. A caught
interrupt is a `try`/`catch`; a result is returned, never put in a box.

## Migration, each stage built, swapped and watched live

1. Spike (done): bus, `ITellsPanel` and `ITimed` middleware, `OpenStash`.
2. The rest of the middleware (done): `IBreakable`, `IRetried`, `IProven`, `ILeavesTidy`, `INeedsStash`, `IInTown`, `IOutOfTown`; the bus
   registered by `AddD2Automation` and started on the first send.
3. Town first: healing, portal trips, the visit, the bus used directly (`IMessageBus`, our wrapper gone) and their thin
   wrappers removed (done: `TownHealer`, `ITownHealer`, `ITownVisits` and the portal role's trips gone; the visit's
   handler runs the registered `TownRoutine`); the stash (done: open, take, store, clear the bag, park and return,
   `StashHandler`; `StashService` keeps its reads); the shops, the sale, the purchases, gold, repairs, the mercenary, the
   belt, the cube and the item chores (done: one `...Commands.cs` beside each service, its `...Handler` taking the service
   and the singleton `GameUi`; `TownServiceRoles.Bus` for one service's action sent by another; the visit's chores send);
   make room (done: `MakeRoom`, the role `IRoomMaker` gone; `InventoryKeeper.GivenUpFor` stays its decision).
4. Movement and interaction: walk, teleport, travel legs, doors, objects, NPCs, pick-up (the commands are in:
   `WalkTo`, `TravelTo`, `GoTo`, `ActivateWaypoint(Here)`, `ExploreLevel` beside the roles in `Navigation`; `TalkTo`,
   `UseObject`, `TouchObject`, `StrikeObject`, `PickUpNearby`, `RecoverQuestItems`, `UseNearbyObjects` in `Interaction`;
   each handler takes the role and awaits its method in the sender's run. Sent by the quests, the
   activities, the farming runs, the preparation, the retreat, the town services, and the navigation's and
   interaction's own parts: the doors, seams, warps and their obstacles, waypoints, legs, exploring, objects, NPCs,
   loot and the corpse; the walk's own mobility keeps its `Walker`, as a command sent from inside the walk would
   walk again). The walk's interjections stay roles run at each step, like the fight's tactics.
5. Combat at the action level: fight a monster, clear around, boss fights (done: `FightMonster`, `ClearAround`, `FightBoss`
   in `Combat/CombatCommands.cs`, their handlers taking `IMonsterFight`, `INearbyFight`, `IBossFight`; sent by the quests,
   the levelling, the boss runs, the agent, the walk's fight on the way, the explorer, the upkeep, the portal, the area clear
   and the boss tactics. The fight's ticks and tactics, and the mercenary's boss fight a quest's seal asks, stay roles).
6. Activities and quests send commands; the routine machinery and twins are deleted (done: every `Routine` member is its
   awaited method, each role's `Runner` is the DI's `StepScope` as `Steps`, the walk's errands, stuck handlers and warp
   obstacles their plain interfaces, the goal runs an activity, its preparation and the levelling in a run of the step
   scope; `PublicAPI.Shipped.txt` reset to 2.0, every removal named in `docs/migration-2.0.md`).

Each stage is its own commits: the move first, then any change of behaviour.

## The API promise, broken once

Nothing outside this repository used the library yet. The public API was reset to the new shape during stages 3 to 6, as
each part moved: a `Routine` member becomes the awaited method that sends the command, its old shape removed in the same
commit and named in the migration note (`docs/migration-2.0.md`). (Changed 18 December 2026, when stage 3 began: keeping
every `Routine` member as a public adapter until stage 6 would write each twice and delete it again.) At stage 6 the
`PublicAPI.Shipped.txt` baseline became 2.0, and from now on the promise of `architecture.md` holds again, with commands
as the stable surface: a new capability is a new command, nothing gains a twin.
