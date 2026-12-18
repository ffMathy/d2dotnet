# Moving to 2.0

In 2.0 her actions are commands sent through Wolverine's `IMessageBus` (see
[Her actions as commands](explanation/safe-points-and-interrupts.md#her-actions-as-commands)), and the routines they
replace are gone. An action is its command: send it (`await bus.InvokeAsync(new HealInTown(90), cancellationToken)`, or
`InvokeAsync<bool>` for one with an answer). A class or role that only sent a command is gone with it. What an action
needs around it (the panel's words, timing, where she must be, a tidy cursor, the open stash) is done by the bus's
middleware, chosen by markers on the command.

## What is gone, and what to use instead

| Gone | Instead |
|---|---|
| `ICommands`, `CommandRuns.SendOr`/`SendOrDo`, `Done`, the bus's wrapper | Wolverine's `IMessageBus` (`InvokeAsync`, `InvokeAsync<T>`); the host starts it once with `StartCommandsAsync`, and a provider that made it is disposed with `await using` |
| `IBreakable<T>`, `IRetried` | a breakable command's handler runs its work in `StepScope.RunForAsync`; a retried one throws for Wolverine's own retry policy |
| `ITownHealer`, `TownHealer` (`HealInTownAsync`), `ITownHealerSteps.Heal`, `TownHealer.Heal`, `TownHeals.Of` | `await bus.InvokeAsync(new HealInTown(below), cancellationToken)` |
| `ITownPortalTrips.TownPortalHomeAsync`/`TakePortalBackAsync`, `ITownPortalTripsSteps.Home`/`Back`, `TownPortalService.Home`/`Back`, `PortalTrips.Home`/`Back` | `await bus.InvokeAsync<bool>(new TakePortalHome(why), cancellationToken)`, `await bus.InvokeAsync<bool>(new TakePortalBack(destination), cancellationToken)`; `ITownPortalTrips` keeps `ScrollsCarried` and `ForgetPortal` |
| `ITownVisits` (`VisitAsync`), `ITownVisitsSteps.Visit`, `TownTasks.Visit`, `TownVisits.Of`, `TownRoutine.Of` | `await bus.InvokeAsync(new VisitTown(profile), cancellationToken)`; `TownRoutine.RunAsync` |
| `Retreat`, `DeathRecovery`, `GameSessionManager`, `GoldFarmRun`, `TownTripCheck`, the travel legs and `GameAgent` taking `ITownHealer`, `ITownVisits` or the portal trips | they take `IMessageBus` |
| `ActivityPreparationRoles.Healer`, `.Visits`, `.Portals` | `ActivityPreparationRoles.Bus` |
