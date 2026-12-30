# Safe points and interrupts

The bot is one logical flow: one thing happens at a time, and only one place sends input. Yet the character must drink, flee or notice
a death in the middle of anything. Two ideas make that work: *safe points*, where the bot looks up, and *interrupts*, the
exceptions thrown there.

## Safe points

At a safe point the [`IHeartbeat`](xref:D2Dotnet.Automation.World.IHeartbeat) beats: it reads them once and runs its guards in order.

| Guard | Notices | Throws |
| --- | --- | --- |
| [`StopKeyGuard`](xref:D2Dotnet.Automation.World.StopKeyGuard) | End held down | [`AutomationStoppedException`](xref:D2Dotnet.Automation.World.AutomationStoppedException) |
| [`DeathGuard`](xref:D2Dotnet.Automation.World.DeathGuard) | Their death | [`CharacterDiedException`](xref:D2Dotnet.Automation.World.CharacterDiedException) |
| [`AreaArrivalGuard`](xref:D2Dotnet.Automation.World.AreaArrivalGuard) | A new area | nothing; publishes [`AreaEntered`](xref:D2Dotnet.Automation.Diagnostics.AreaEntered) |
| [`StuckWatchdog`](xref:D2Dotnet.Automation.World.StuckWatchdog) | Five minutes within one small spot, unless a champion, unique or boss is still losing life there | [`AutomationStoppedException`](xref:D2Dotnet.Automation.World.AutomationStoppedException) |

A beat happens

- whenever the character is read through [`HeartbeatPlayer`](xref:D2Dotnet.Automation.World.HeartbeatPlayer), which every step of a walk and every round of a fight does;
- at every wait, when [`ClockOptions`](xref:D2Dotnet.Automation.World.ClockOptions)' `BeatOnWait` is on and the flow was given its heartbeat with `BeatOn`. A long wait is cut
  into slices of 100 ms (`BeatEvery`), so a death during a ten second speech is noticed at once.

This is why every wait goes through [`IGameClock`](xref:D2Dotnet.Automation.World.IGameClock) and gives its reason: `Thread.Sleep` is banned in the automation packages at
compile time.

## Their life

Potions and retreats are not a guard's. The walk, the fight and the pick-up ask [`IFieldUpkeep`](xref:D2Dotnet.Automation.Survival.IFieldUpkeep), which reads a
[`SurvivalContext`](xref:D2Dotnet.Automation.Survival.SurvivalContext) and asks the [`ISurvivalPolicy`](xref:D2Dotnet.Automation.Survival.ISurvivalPolicy): drink, wait for mana, retreat to town, or leave the game. The last two are
interrupts.

## Interrupts

Everything that ends what the character is doing derives from [`AutomationInterruptedException`](xref:D2Dotnet.Automation.World.AutomationInterruptedException). The [`GoalRunner`](xref:D2Dotnet.Automation.Goals.GoalRunner) catches it and hands it
to the first handler that claims it:

| Interrupt | Meaning | What the runner does |
| --- | --- | --- |
| [`LowLifeException`](xref:D2Dotnet.Automation.World.LowLifeException), [`TooDangerousException`](xref:D2Dotnet.Automation.Combat.TooDangerousException) | Too much for them here | Out of the game; again in a new one |
| [`NeedTownException`](xref:D2Dotnet.Automation.World.NeedTownException) | An errand: selling, repairs, healing | To town by portal, and back |
| [`CharacterDiedException`](xref:D2Dotnet.Automation.World.CharacterDiedException) | The character died | Back to life, to their corpse, and again |
| [`NavigationStuckException`](xref:D2Dotnet.Automation.World.NavigationStuckException) | No way through | Again from where the character is; the third time in a row, a new game |
| [`AutomationStoppedException`](xref:D2Dotnet.Automation.World.AutomationStoppedException) | End, the game gone, too many tries | The run ends |
| [`NotInGameException`](xref:D2Dotnet.Automation.World.NotInGameException) | The game gone (a stop of its own type) | The run ends; inside a beat, only the beat ends, as the game left under it while the character was leaving it |

An exception that is no interrupt is a bug: it is logged with a screenshot and the activity is tried again, and the fifth
within ten minutes ends the run.

A quest is tried up to 300 times: each try is experience. Thirty deaths end the run.

## What this asks of your code

- **Never swallow an interrupt.** A `catch (Exception)` round a step hides their death. A test fails the library's build on one.
- **Begin anywhere.** An activity is started again after every interrupt, from town or from the middle of a level. Look at
  the game to see what is left, rather than remember it.
- **Wait through the clock**, with a reason.
- **Give a long computation a beat** of its own ([`IHeartbeat`](xref:D2Dotnet.Automation.World.IHeartbeat)).

Cancellation is something else: a cancelled `CancellationToken` means nobody wants the run any more. It ends in an
`OperationCanceledException`, which no handler recovers from.

## The one thread beside the flow that acts

The flow's heartbeat beats only at its waits and reads, so a stretch of pure work (a path searched) left their life unseen
for up to a second. The [`SurvivalWatch`](xref:D2Dotnet.Automation.Survival.SurvivalWatch) looks every 50 ms whenever the
flow has not beaten for 100 ms: it drinks from the belt, or for a flight out of the game opens the game's menu (the game
stands still) and leaves the flight to the flow's next beat. Its keys cannot fall between an aim and its click: sends go
one at a time under a lock, and an aimed click's hover is a clock wait, which beats, so the watch stands aside then. The watchers that do run beside the bot ([`Watchdog`](xref:D2Dotnet.Automation.Diagnostics.Watchdog), [`HangProbe`](xref:D2Dotnet.Automation.Diagnostics.HangProbe), [`IdleMonitor`](xref:D2Dotnet.Automation.Diagnostics.IdleMonitor)) only look
and log; they show when a safe point was too long in coming.

## Their actions as commands

An action a player would name and that takes game time (opening the stash, being healed, a town portal home or back,
a town visit; the rest follow) is sent as a command through Wolverine's `IMessageBus` (`InvokeAsync`), and runs in the
sender's flow: an interrupt thrown inside reaches the sender as thrown. What every such action needs around it is said by a marker on the command
and done the same way every time:

- [`ITellsPanel`](xref:D2Dotnet.Automation.Steps.Commands.ITellsPanel): the panel shows what the character is doing while it runs.
- [`ITimed`](xref:D2Dotnet.Automation.Steps.Commands.ITimed): the log says so when it takes longer than its budget.
- [`IInTown`](xref:D2Dotnet.Automation.Steps.Commands.IInTown) and [`IOutOfTown`](xref:D2Dotnet.Automation.Steps.Commands.IOutOfTown):
  refused at once, with the reason, when the character is not where it needs them.
- [`IProven`](xref:D2Dotnet.Automation.Steps.Commands.IProven): a picture for the proof trail when it starts and when it is over.
- [`ILeavesTidy`](xref:D2Dotnet.Automation.Steps.Commands.ILeavesTidy): nothing left on their cursor and no panel open after it.
- [`INeedsStash`](xref:D2Dotnet.Automation.Steps.Commands.INeedsStash): the stash opened before it.

A command that must stop at its next safe point when a rule says so runs its work in a run of the step scope with that
rule; one the game may refuse throws, and Wolverine's own retry policy runs it again. The bus is registered with the
rest of the library, and the host starts it once (`StartCommandsAsync`) before the first command.
