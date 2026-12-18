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

## Cross-cutting work is middleware, chosen by a marker on the command

A command declares what it needs by marker interfaces; middleware written once does it the same way every time. Never
hand-write in an action what a marker covers.

| Marker | Middleware does | Status |
|---|---|---|
| `ITellsPanel` (`Doing`, in a player's words) | opens the panel's task before, closes it in `Finally` | built |
| `ITimed` (`Budget`) | logs "Slow: ... took N ms (budget M)" | built |
| `IBreakable` (a break-off rule) | registers the rule for the command's run; checkpoints inside ask it | to build |
| `INeedsPanel` (stash, shop, inventory, none) | opens or closes the panel before; stows the cursor and closes panels in `Finally` | to build |
| `IProven` | screenshots at start, on failure and when done | to build |
| `IRetried` (attempts, a `Taken()` check) | repeats a refused click until the game shows it was taken | to build |
| `IInTown` / `IOutOfTown` | fails at once with the reason when the precondition does not hold | to build |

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
2. The rest of the middleware (`IBreakable`, `INeedsPanel`, `IProven`, `IRetried`, the town preconditions).
3. Town first: stash, shop, sell, buy, make room, repair, portal trips.
4. Movement and interaction: walk, teleport, travel legs, doors, objects, NPCs, pick-up.
5. Combat at the action level: fight a monster, clear around, boss fights.
6. Activities and quests send commands; the routine machinery, twins and late wiring are deleted.

Each stage is its own commits: the move first, then any change of behaviour.

## The API promise, broken once

Nothing outside this repository uses the library yet. At stage 6 the public API is reset once to the new shape (a 2.0
baseline in `PublicAPI.Shipped.txt`, the old shape listed in a migration note); from then on the promise of
`architecture.md` holds again, with commands as the stable surface: a new capability is a new command, nothing gains a
twin. Until then, keep the promise.
