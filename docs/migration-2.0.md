# Moving to 2.0

In 2.0 her actions are commands sent through a bus (see
[Her actions as commands](explanation/safe-points-and-interrupts.md#her-actions-as-commands)), and the routines they
replace are gone. A service's public method is the action's one entry: await it. What it needs around it (the panel's
words, timing, where she must be, a tidy cursor, the open stash, breaking off, retries) is done by the bus, chosen by
markers on the command.

## What is gone, and what to use instead

| Gone | Instead |
|---|---|
| `ITownHealerSteps.Heal`, `TownHealer.Heal`, `TownHeals.Of` | `await healer.HealInTownAsync(below, cancellationToken)` (sends `HealInTown`) |
| `ITownPortalTripsSteps.Home`/`Back`, `TownPortalService.Home`/`Back`, `PortalTrips.Home`/`Back` | `await portals.TownPortalHomeAsync(why, cancellationToken)`, `await portals.TakePortalBackAsync(destination, cancellationToken)` (send `TakePortalHome`, `TakePortalBack`) |
| `ITownVisitsSteps.Visit`, `TownTasks.Visit`, `TownVisits.Of`, `TownRoutine.Of` | `await visits.VisitAsync(profile, cancellationToken)` (sends `VisitTown`); `TownRoutine.RunAsync` |
