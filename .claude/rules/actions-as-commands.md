---
paths:
  - "src/**"
  - "tests/**"
  - "docs/samples/**"
---

# Actions as commands on a bus; cross-cutting work as middleware

The user, 18 December 2026: "go more back to the way of having services, but the atomic reusable parts like walking,
selling, making space could turn into Wolverine commands and queries, with middlewares that handle cross-cutting concerns
based on interfaces of the commands." Adopted; the spike is in (commit ce15dd4e: `OpenStash`). New and reworked actions
follow it; the routines are migrated away stage by stage.

## Three kinds of code, one shape each

- **Service**: knowledge and state; reads the game, remembers, decides. A plain DI class (`WishList`, `SellPolicy`, the
  pathfinder, the skill tables).
- **Command**: an action a player would name that takes game time (100 ms or more): `WalkTo`, `TeleportTo`,
  `TakePortalHome`, `OpenStash`, `StoreItem`, `SellLoot`, `BuyPotions`, `MakeRoom`, `PickUp`, `TalkTo`, `FightMonster`,
  `ClearAround`. A record, its handler a static class beside it (`OpenStashHandler.Handle(command, service, ct)`), sent
  through `ICommands.SendAsync<T>` (in `Steps/Commands`; the bus itself is registered by `AddCommands` in
  `D2Dotnet.Extensions.DependencyInjection`, so `D2Dotnet.Automation` keeps no dependency on Wolverine).
- **Query**: a decision with its reason and no input to the game (`ChooseTarget`, `WhereToLand`, `WhatToSell`).
- One click, one key or one read stays a method. **Fight tactics stay strategy roles**: they run every tick; a bus per
  tick buys nothing. Roles that differ by class (`IMobility`, `IAttackStrategy`, `IFightTactic`, `ISurvivalPolicy`) stay DI
  services that handlers call, so a user still swaps behaviour by replacing the role, not the handler.

## One shape per action

- The service's public method is the action's one entry: it sends the command (`Commands.SendOr(command, Work, scope, ct)`, or `SendOrDo` for one that gives nothing),
  and the handler, a static class beside the command, runs the service's `internal` work method. No `Routine` twin, no
  public `...Core` twin, no `StrongBox` result: the handler returns the result, always as a `Task<T>` (Wolverine finds no
  handler for a synchronous one that returns a value, as it takes that for a message to send on).
- The library always registers the bus (`AddD2Automation` calls `AddCommands`), and it starts on the first command sent:
  nothing is started by hand. A service built by hand without a bus (`Commands` left null, in a test) runs the work
  directly, without the middleware.
- A caller that orchestrates (an activity, a quest, a town task) calls the services' public methods as before; the
  command is the service's business.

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
| `IBreakable<T>` (`BreakOff`, `BrokenOff`) | its own run of the step scope: every checkpoint inside asks the rule, and a break-off ends it with `BrokenOff(why)` | `CommandRuns`, around the send |
| `IRetried` (`MostAttempts`, `Taken(result)`) | sent again until the result shows the game took it, at most so many times | `CommandRuns`, around the send |

Break-off and retries go round the send, not in Wolverine's middleware, as they must catch and repeat the handler.

Middleware never catches an `AutomationInterruptedException`: it passes through untouched to the `IInterruptHandler`s
(`CommandsTests`). Handlers run inline in the caller's flow (`InvokeAsync`), so the step scope's `AsyncLocal` flows in.

## What stays of the step scope

Middleware wraps a whole command and cannot stop a walk between two strides, so the ambient checkpoint stays
(`StepScope.MarkAsync`, throwing `StepBrokenOffException`) along with the tree's open and close. Going, as each part
moves: `Routine`, `RoutineRunner`, the combinators (`Do`, `Then`, `Each`, `Until`, `Under`, `Catching`), `PullAsync`, `Offer`,
`IBetweenSteps`, the `...Steps` twin interfaces, the `...Core` twins and their `StrongBox` results, and the `Late<>` and
`init`-property wiring they need. Don't add to any of them.

## Migration, each stage built, swapped and watched live

1. Spike (done): bus, `ITellsPanel` and `ITimed` middleware, `OpenStash`.
2. The rest of the middleware (done): `IBreakable`, `IRetried`, `IProven`, `ILeavesTidy`, `INeedsStash`, `IInTown`, `IOutOfTown`; the bus
   registered by `AddD2Automation` and started on the first send.
3. Town first: stash, shop, sell, buy, make room, repair, portal trips.
4. Movement and interaction: walk, teleport, travel legs, doors, objects, NPCs, pick-up.
5. Combat at the action level: fight a monster, clear around, boss fights.
6. Activities and quests send commands; the routine machinery, twins and late wiring are deleted.

Each stage is its own commits: the move first, then any change of behaviour.

## The API promise, broken once

Nothing outside this repository uses the library yet. The public API is reset to the new shape during stages 3 to 6, as
each part moves: a `Routine` member becomes the awaited method that sends the command, its old shape removed in the same
commit and named in the migration note (`docs/migration-2.0.md`). (Changed 18 December 2026, when stage 3 began: keeping
every `Routine` member as a public adapter until stage 6 would write each twice and delete it again.) At stage 6 the
`PublicAPI.Shipped.txt` baseline becomes 2.0, and from then on the promise of `architecture.md` holds again, with commands
as the stable surface: a new capability is a new command, nothing gains a twin. Outside the parts being moved, keep the
promise meanwhile.
