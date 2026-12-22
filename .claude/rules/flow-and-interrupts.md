---
paths:
  - "src/**"
  - "tests/**"
---

# The flow: one thread of play, safe points, interrupts, the game's scope

## One flow, four small pieces

There is no supervisor thread. Four pieces sit on the bot's single logical flow:

- `GoalRunner` (L5) asks the goal for candidates, picks one through `IActivitySelector` with a reason, runs it, routes
  interrupts.
- `IHeartbeat` (L1) runs its guards (End key, death, arrival, stuck) at each safe point.
- `SurvivalCheck` (L3) evaluates `ISurvivalPolicy`, drinks through `PotionDrinker`, throws `LowLife`/`NeedTown`.
- `InterjectionRunner` (L3) runs the wanted `IInterjection`s at a walk step or fight tick, never nested.

**Safe points are named**: each walker step, each `FightEngine` tick, each `IGameClock` wait (`ClockOptions.BeatOnWait`, on in
the SampleBot). The `Watchdog` thread only reads: it logs a heartbeat gap over 500 ms in a game, and after five minutes
without one publishes `FlowHung`, and the process ends with exit code 4 for the supervisor to start it again.

## The survival watch, the one thread beside the flow that acts

The heartbeat beats only at the flow's waits and reads, and a stretch with neither (a path searched, a map made) left their
life unseen for up to 924 ms (runs 2948-2950: full life to dead in 4.3 s at the Countess). So `SurvivalWatch` looks every
50 ms, but only once the flow has not beaten for 100 ms. It drinks from the belt at once (`IKeysBeside`, beside the input
lock, waiting at most 100 ms for a Shift-held click to end, so the potion never goes to the mercenary). For a flight out of
the game it opens the game's menu, which stops a single-player game at once, and the flow takes the flight at its next
beat (`SurvivalGuard`); the flow's input is held back meanwhile (`SendThenHold`). For a flight to town it only keeps the
decision for the flow.

## Interrupts and cancellation

- **One token**, the host's (Ctrl+C, the supervisor's hold file), passed down through every call. A game or an activity has
  none of its own. Cancellation means "stop, nobody needs this": every async method observes it, every clock wait checks
  it, and `OperationCanceledException` is never an error to recover from.
- **Interrupts** mean "something happened in the game": `LowLifeException`, `NeedTownException`, `TooDangerousException`,
  `NavigationStuckException`, `CharacterDiedException`, `AutomationStoppedException`, all `AutomationInterruptedException`s
  with a reason in plain words, thrown where the danger is seen.
- `GoalRunner` catches only those and hands each to the first `IInterruptHandler` that claims it, which returns `Resume`,
  `Reselect`, `NewGame` or `Stop(exitCode)`. Exit codes: 0 done, 1 not started or stopped, 2 stopped or fled, 4 hung.
- A step's run breaks off with `StepBrokenOffException` (an interrupt, so no broad catch swallows it), caught only by the run
  that broke off.

## Steps, checkpoints and the panel's tree

A long action is plain async code that awaits a checkpoint (`StepScope.MarkAsync(Checkpoint)`) where it may be stopped;
the scope flows with the call (`AsyncLocal`), so a method awaited inside a run marks in it without being handed anything.
A run (`StepScope.RunAsync`/`RunForAsync`) gives a break-off rule, asked at every checkpoint of every run it is in, the
outermost first; `finally` blocks leave nothing held (the cursor, a panel). `using (scope.Task("fighting Mephisto"))` opens a
task of the panel's tree (at most ten levels shown, the step at the tip). The marks are the only writer of the panel's
step. `StepScope.StepAsync` runs one step as a run of its own. The routines' combinators and twins are gone (`actions-as-commands.md`).

## Scopes, and when the class is known

The class is known only once in a game, so `GoalHost` works in this order: the process's singletons (install, database,
maps, offsets, the input hook, whose guard stays between runs, `ProcessTuning`); `GameEntry` past the title screen into a
game (offline, the last played character); `CurrentGame.OpenGameScope` opens one DI scope holding only `CharacterContext`
and their `CharacterProfile`. Every role is a singleton of the game's provider and asks `CurrentGame` for the profile each
time, keeping nothing of it; `ValidateScopes` and `ValidateOnBuild` catch a singleton that captures the scoped context. On
entering a new game the `IGameLifecycleHandler`s run in order: the scope is replaced, and everything that held for the old
game (unit ids, spots of its map) is cleared (`OldGameForgotten` and the services' own handlers; `RoleRegistrationTests`
fails on a role that keeps unit ids and is not cleared). DI scopes are flat: no nested scopes. Per-call state
(`WalkSession`, `FightSession`) is a plain object made by the call, so a nested walk never overwrites the outer one's path.
