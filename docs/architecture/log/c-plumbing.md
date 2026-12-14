# Phase C: plumbing that removes statics, behaviour unchanged

(Each stage as it was planned, then what was done. Where one says *scoped*, section 7.3 has what came of it.)


## Stage 14: Composition root, reporter, input stats

Program.cs builds a `ServiceCollection`; `Bot`, `GameReader`,
`GameWindow`, the input, and the new `ActivityReporter`, `InputStats` and `AutomationEventBus` are singletons.
The static `Bot.Step/Why/Because/Where/Log/InputCount/LastInputAt` become forwarders to them.

*Working:* every call site unchanged. *Verify:* the watchdog, hang probe and idle log still fire (provoke a hang
with a debug flag); the overlay still shows the step.

*Done:* `D2Dotnet.Automation.Diagnostics` holds `IActivityReporter`/`ActivityReporter` (Step and Where volatile,
the reasons a stack under their own lock, `Why` as before; also `LastLogAt` and `Logged()`, the old `_lastLog`,
from a `TimeProvider`), `InputStats` (`Record()`, `Count`, `LastAt`: Interlocked, from a `TimeProvider`) and
`IAutomationEvents`/`AutomationEventBus` (handlers per event type, copied on change, called on the publisher's
thread), with the first event, `LogWritten`. `D2Dotnet.Extensions.DependencyInjection` has `AddD2Automation()`,
which adds with `TryAdd` the clock, those three and the stage-13 stores (over `DataFolder.DefaultPath()`). In the
SampleBot, `BotDiagnostics` holds the three instances; `Bot.Step`, `Why`, `Because`, `Where`, `_lastLog`,
`InputCount` and `LastInputAt` forward to them, and `Bot.Log` notes the time on the reporter and publishes
`LogWritten`, which the overlay takes (Program.cs subscribes `Overlay.Add`, the screenshot lines left out as
before). Program.cs builds a `ServiceCollection` at the start (the install, its database and map generator, the
`BotDiagnostics` and `BotStores` instances, then `AddD2Automation`) and, once the game is entered, adds the process,
the reader, the `GameWindow`, the `IGameInput` (the recorder's decorator around it under `--record`), `Bot` and
`QuestRunner` as singletons and builds the provider (`ValidateScopes`, `ValidateOnBuild`); the main bot is resolved
from it. Two departures from the text, and why: the process and the reader are registered as the instances made
where they always were (the offsets, the hook and the recorder need them before any game is entered, and the
provider's disposal would otherwise change when the process handle closes); and the short-lived bots of the title
screen and the character selection (each with a window of its own, made before the game) stay outside the
container. `GameInput.cs` calls `BotDiagnostics.Inputs.Record()` instead of `Bot.InputCount++` and the
`LastInputAt` write, the only call site changed (a counter can no longer be written from outside). A debug flag,
`D2_HANG=<seconds>`, makes the bot stand silent that long before it plays, for the live check. `DiagnosticsTests`
pin the reporter's reasons, the clock's times, the counts (also from many threads), the bus, the forwarders and
`AddD2Automation`'s `TryAdd`. Built and unit-tested only, as this run asked; no live run yet.
Deferred live check: with `D2_HANG=60` out of town among monsters, the log shows the hang probe line after about 5 s
(no input, monsters within 12, with `Where` and the step "a hang provoked for 60 s (D2_HANG)"), the watchdog's
"Watchdog: nothing logged and no move for 45 s; the step is: ..." with its screenshot, and an Idle line when she
moves again with its input count; without the flag, the overlay's panel shows the step and the why as before and its
recent lines and events (a kill, a quest done) still appear; `--record` still records the input; no new Idle or
Slow line against the baseline.

## Stage 15: IGameClock

`GameClock` on `TimeProvider` with `Sleep`, `DelayAsync` and `UntilAsync`, each measured and
logging Idle/Slow with its reason. Replace every `Thread.Sleep(n)` in SampleBot (248 sites, mechanical) with
`Clock.Sleep(TimeSpan.FromMilliseconds(n), "<method>")`, then ban `Thread.Sleep` and a bare `Task.Delay`. The
heartbeat at waits stays **off**.

*Working:* `Sleep` is the same wait. *Verify:* a FakeTimeProvider test; a live Act 1 run whose Idle/Slow lines
match the baseline (they now name their reason).

*Done:* `D2Dotnet.Automation.World` holds `IGameClock`, `GameClock` and `ClockWait`. On `TimeProvider.System`,
`Sleep` without a token that can be cancelled is `Thread.Sleep(duration)` itself (the SampleBot sets the timer
period to 1 ms, so it is the same wait, also its exception for a negative duration, which `TimedTeleport`'s
`ready - DateTime.UtcNow` keeps); with such a token it waits on the token's handle; on any other provider it waits
on that provider's timer. `DelayAsync` is `Task.Delay` with the clock's `TimeProvider`. `UntilAsync` takes a
`Func<bool>` checked at once and every `PollInterval` (25 ms) for now, as `IGameState` and its generations come at
stage 16, which adds the overload the section 5.1 interface names; nothing calls it yet. Each wait is noted for its
thread while it runs (`WaitOn(managedThreadId)`) and measured when it ends, logged through `ILogger<GameClock>`
(`[LoggerMessage]`): a wait asked for 200 ms or more is "Idle: a wait of N ms in Why." at Debug, a wait that
overran what it asked by over 200 ms is "Slow: the wait in Why took N ms (M ms asked)." at Information,
`UntilAsync` logs "Slow: waiting for Why took N ms." over 200 ms and "... gave up after N ms." on its timeout. Why
the deliberate waits are Debug and the idle log names them instead: logging every wait of 200 ms or more as its own
line would add dozens of lines a minute that the baseline does not have, and the plan asks for the same Idle/Slow
lines, now with their reason; so the SampleBot's idle log (started on the bot's thread, which it now remembers) adds
the clock's waits it saw on that thread during the stretch, counted by reason and length, the three most frequent
named: "Idle 640 ms: stopped ... (waits: Shop.ChooseOption, 300 ms; TalkTo, 50 ms x4) [3 inputs in it ...]".
The SampleBot's 250 `Thread.Sleep(n)` sites (the 248 counted, two more since) are now
`Clock.Sleep(TimeSpan.FromMilliseconds(n), "Method")` (a TimeSpan argument kept as it was), rewritten by a Roslyn
pass over the syntax tree, the reason the enclosing method or local function, `Type.Method` outside `Bot`, `Main`
for Program.cs's top-level statements. `Clock` is `BotClock.Clock` (a `global using static`), a `GameClock` on the
system's time whose `ILogger` is `BotLogger<T>`, which writes Information and up to `Bot.Log`; the composition root
registers it as `GameClock` and `IGameClock`, and `AddD2Automation` adds one with `TryAdd` (on the registered
`TimeProvider`, with `ILogger<GameClock>` when one is registered). `BannedSymbols.Waits.txt` bans `Thread.Sleep`
and the four `Task.Delay` overloads without a `TimeProvider` (RS0030, an error) in the SampleBot and the automation
projects, not in the core library (the launcher's wait) nor the tests; the clock's own `Thread.Sleep` is the one
suppressed. The heartbeat at waits stays off. `GameClockTests` (FakeTimeProvider: a sleep lasts what was asked,
is shown on its thread meanwhile, the Idle and Slow lines, cancellation on both clocks, the negative duration,
`DelayAsync`, `UntilAsync` met, slow and timed out, the idle log's naming of the waits, the composition root's
clock shared with `AddD2Automation`) and `OneWaitPrimitiveTests` (no `Thread.Sleep` or bare `Task.Delay` in the
sources, the ban file's entries) pin it. Built and unit-tested only, as this run asked; no live run yet.
Deferred live check: a `--trail` Act 1 run plays as before (no new stall, no exception from a wait); its Idle lines
are those of the baseline in number and length, each now ending with "(waits: ...)" naming the clock's waits on the
bot's thread (for example a Shop or TalkTo wait in town); any "Slow: the wait in ... took" line is a real overrun to
look into (thread starvation), not a deliberate wait; the hover override still lands clicks (its 4 ms writes go
through the clock); no new Idle or Slow stretch over 200 ms against the baseline.

## Stage 16: IGameState and IHeartbeat

`CachedGameState` (a cache per generation; the generation is bumped by
`InstrumentedGameInput` and by every clock wait) and `Heartbeat` with the guards `StopKeyGuard`, `DeathGuard`,
`AreaArrivalGuard` and `StuckWatchdog`, cut from `Bot.Player()` (104-128) in order. `Bot.Player()` becomes
`{ _heartbeat.Beat(); return _state.Player; }`. `Bot.Proof` call sites publish events; `ProofTrail` subscribes.

*Working:* same reads, same reactions, same order. *Verify:* live: the End key, a death and respawn, the arrival
screenshots in the trail, a stuck case.

*Done:* `D2Dotnet.Automation.World` holds `IGameState`/`CachedGameState` (each part read through the reader's own
public read, so a recording and a replay see the same reads, and cached as one immutable entry per generation),
`GameStateGeneration` (one per process, Interlocked), `IHeartbeat`/`Heartbeat` (guards by `Order`, then as given;
`Beat(HeartbeatContext)` lets the caller keep the player the guards checked), `IHeartbeatGuard`,
`HeartbeatContext` (the player read once, by the first guard that asks), the guards `StopKeyGuard` (over an
`IStopKey`), `DeathGuard` (`Suspended` while she is brought back to life), `AreaArrivalGuard` (`LastArea`,
`ArrivedAt`) and `StuckWatchdog` (`StuckWatchdogOptions`: 25 subtiles, 5 minutes, the 30 s gap), and the
interrupts `AutomationInterruptedException`, `AutomationStoppedException` and `CharacterDiedException`. The
events `AreaEntered`, `CharacterDied`, `CharacterStuck` and `KeyMoment` join `LogWritten` in Diagnostics.
`GameClock` takes the generation and moves it on as each wait ends (and at each poll of `UntilAsync`);
`AddD2Automation` adds the generation and gives it to its clock. In the SampleBot, `BotClock.Generation` is the
process's; `InstrumentedGameInput` (wrapped round every input `InputTo` makes) moves it on after each send;
`BotHeartbeat` (one per `Bot`, made on first use) holds the state, the four guards and the `ProofTrail`;
`Bot.Player()` is `State.Invalidate(); var beat = Heartbeat.NewContext(); Heartbeat.Beat(beat); return beat.Player;`.
`Bot.Proof` publishes a `KeyMoment`; `ProofTrail` (the trail's folder, count, timer and `StartTrail`'s body,
moved out of Bot.Diagnostics.cs) takes a screenshot on `KeyMoment`, `AreaEntered` ("arrived in ...") and
`CharacterDied` ("died"), as `Player()` did; the bot logs a `CharacterStuck` with `Failure` before the stop.
`BotStopped` and `Died` are now global aliases of `AutomationStoppedException` and `CharacterDiedException`, so
every throw and catch compiles unchanged and catches what the guards throw. The SampleBot registers the
generation, and the main bot's `IGameState` and `IHeartbeat`. Departures from the text, and why:
`Player()` invalidates the state before its beat, so each call still reads afresh as it always did (callers read
it again in loops with no wait or input between, and the golden tests change the replayed player between calls;
caching across calls is a later `behaviour:` change, once the reads go through `IGameState`), and it returns the
beat's player rather than `_state.Player` (another thread's clock wait can move the process's generation on between
the beat and the return: the first full test run showed the second read); `IGameState.Quests` is the reader's
`IReadOnlyDictionary<QuestId, QuestStatus>` (there is no `QuestLog` type), and `Player` throws an
`AutomationStoppedException` ("Not in a game any more.") when no game runs, as `Player()` did; the `UntilAsync`
over the state is the extension `GameStateWaits.UntilAsync(clock, state, done, ...)`, checked once a generation
(the clock is one for the process, made before any game is read; the state is the game's); and the guards
publish on a bus of each bot's own (`BotHeartbeat.Events`), not the process's, because the trail and the reaction
to being stuck were each bot's and the bots of the title screen and the character selection stay alive beside
the main one (on the process's bus, each would take the main bot's screenshots again); the game scope's bus of
section 7.3 takes its place. `HeartbeatTests` pin the cache per generation, the clock's and the input's moves,
`UntilAsync` over the state, the order and the one read of a beat, the End key before the read, the death (event
then exception, suspended) and the arrival, and `StuckWatchdog` against `WatchForStuck` kept verbatim over 200
random walks (gaps, steps away, area changes); `PlayerHeartbeatGoldenTests` check `Bot.Player()` over every
recorded moment (the moment's player, one read a call, the area noted once), the death, no game, and `Proof`
without a trail. Built and unit-tested only, as this run asked; no live run yet.
Deferred live check: a `--trail` run in Act 1 plays as before; the trail holds an "arrived in <area>" screenshot at
each new area and the key moments as before (quest start, boss found and killed), each file name carrying the
area; holding End stops her with "End pressed." and exit code 1; a death (let her die, or provoke one) gives the
"died" screenshot, "Died in ..." in the log, Esc on the death screen with no second death thrown while she comes
back, and the corpse run; the "Moving (...) N s after arriving" lines still appear once an area; a stuck case
(stand her in a corner for five minutes with a debug stand, or `D2_HANG=330` out of town) logs "Stuck: within 10
tiles of ... (doing: ...)" with its screenshot and stops; `--record` still records the same reads (one
`MainPlayer` read per `Player()` call); no new Idle or Slow line against the baseline.
