# 7. Supervisor and cancellation

## 7.1 The pieces

The "supervisor" is not one class and not a second thread. It is four small pieces on the bot's single logical flow:

| Piece | Does | Replaces |
|-------|------|----------|
| `GoalRunner` (L5) | asks the goal for candidates, picks one through `IActivitySelector` with a reason, runs it, routes interrupts | `QuestRunner.Run` (Quests.cs:836-1084) |
| `IHeartbeat` (L1) | runs the guards (End key, death, arrival, stuck) at each safe point | the side effects inside `Bot.Player()` |
| `SurvivalCheck` (L3) | evaluates `ISurvivalPolicy`, drinks through `PotionDrinker`, throws `LowLife`/`NeedTown` | `DrinkIfNeeded`, called at the same ~12 sites as today |
| `InterjectionRunner` (L3) | runs the wanted `IInterjection`s at a walk step or fight tick, never nested | the inline chores of `WalkToCore` and the re-entrancy flags |

**Safe points** are named, not implicit: each `Walker` step, each `FightEngine` tick, each `IGameClock` wait (once
stage 23 turns it on) and each `IGameState` read made through the `Bot.Player()` forwarder during migration. There
`Heartbeat.Beat()` runs. `SurvivalCheck` stays at today's call sites (UseObject, EnterTownPortal, CastTownPortal,
PickUpNearby, the walk and fight loops). Calling it from every clock wait too is a later `behaviour:` change, made
in shadow mode first.

The `Watchdog` thread only reads (`HeartbeatGapMonitor`, stage 23). It logs `No heartbeat for 1.2 s in Step "..."`
whenever `LastBeat` falls behind 500 ms in a game. That shows any step that would block a potion, so the single-thread model is checked, not assumed.

## 7.2 Interrupts and cancellation

There is one token, the host's (Ctrl+C, supervise.sh's hold file), passed down through every call. A game or an activity has
none of its own: an interrupt ends an activity, and a new game is one of the things its handler may then begin.

- **Cancellation** means "stop, nobody needs this any more": host shutdown. Every async method observes it and every
  `IGameClock` wait checks it. `OperationCanceledException` is never taken for an error to recover from: the run ends there.
- **Interrupts** mean "something happened in the game": `LowLifeException`, `NeedTownException`,
  `TooDangerousException`, `NavigationStuckException`, `CharacterDiedException`, `AutomationStoppedException`, all
  deriving from `AutomationInterruptedException` and carrying a plain-words reason. They are thrown where they are
  thrown today (a heartbeat guard, the survival check, the walker's give-up, `FightNearby`), so every unwind point
  stays where the live fixes expect it.
- `GoalRunner` catches only `AutomationInterruptedException` and hands it to the first `IInterruptHandler` that
  claims it. The handler returns `Resume` (retry the same activity: today's NeedTown rule), `Reselect`, `NewGame`
  or `Stop(exitCode)`. Exit codes stay 0 (done), 1 (stopped), 2 (error) for `supervise.sh`, and 4 when the flow hung: no heartbeat for five minutes in play, which no guard can stop as guards run at the beats, so the watchdog publishes `FlowHung` and the library ends the process for the supervisor to start it again.
- `agent.RunAsync(activity, ct)` gives a script outside the goal runner the same handler chain.

The survival watch (`SurvivalWatch`) is the one thread beside the flow that acts. The heartbeat beats only at the flow's
waits and reads, and a stretch with neither (a path searched, a level's map made) left her life unseen for up to 924 ms
(runs 2948 to 2950; at the Countess in run 2948 she went from full life to dead in 4.3 s). So the watch looks every
50 ms, but only once the flow has not beaten for 100 ms: while the flow beats, the heartbeat's own check looks and the
watch does nothing. It drinks from the belt at once. For a flight out of the game it opens the game's menu, which stops
a single-player game at once, and the flow takes the flight at its next beat (`SurvivalGuard`). For a flight to town it
only keeps the decision for the flow.

Two senders of input, one send at a time: `InstrumentedGameInput` sends under a lock, each send whole (a Shift held
for it is let go of before the next). A belt's potion is the exception (`IKeysBeside`): it needs no aim and no hover,
so it goes straight to the game beside any send, as a player drinks while casting, and waits only, up to 100 ms, for a
Shift-held click to end, so the potion is never given to the mercenary. (09:51, 17 December 2026, the Hell Stony Tomb:
the watch's potions waited behind a cast's send that never ended, and she died with her belt full.) Once the watch has opened the menu, the flow's clicks and keys are held back (`SendThenHold`) until the flow takes
the flight, so none lands on the menu's buttons.

## 7.3 Scopes and when the class is known

The class is only known after entering a game. `GoalHost` therefore works in this order:

1. Process singletons start: install, database, map generator, `GameProcess`, offsets (`GameOffsets.LoadOrScan`
   with the per-build file), `InputHook` (installed before the first input; its guard stays between runs),
   `WindowMessageInput`, `ProcessTuning` (timer resolution and keep-awake, undone on dispose), the reporter, the
   event bus, the stores.
2. `GameEntry` gets past the title screen, picks the character (`ICharacterSelectionPolicy`: offline, last played)
   and enters a game.
3. `CurrentGame.OpenGameScope` (over `GameScopeFactory`) opens one DI scope, reads `MainPlayer.Class` and sets the scoped
   `CharacterContext` (name, class, difficulty, `CharacterProfile` from `ICharacterProfileProvider`).
4. Only those two, the context and the profile, are in that scope. Every role is a **singleton of the game's provider**, the
   ones that read the profile (`IAttackStrategy`, `IPositioning`, `IMobility`s, `IFightTactic`s, `IRestockPlan`...)
   included: they ask `CurrentGame` for it each time and keep nothing of it. `ValidateScopes = true` and
   `ValidateOnBuild = true` in the SampleBot catch a singleton that captures the scoped context.
5. `GoalRunner` runs on over the games. On entering a new one the `IGameLifecycleHandler`s run by their order:
   `GameScopeOnEntry` disposes the old scope and opens the new game's, and `PortalTracker`, `MercenaryService`,
   `RunewordPlanner`, `OutfitPlanner`, `SellPolicy` and `OldGameForgotten` (for every other role that keeps unit ids or spots of a map)
   clear what held for the old game only. `RoleRegistrationTests` fails on a role that keeps unit ids and is not cleared.

Microsoft's DI scopes are flat, so no nested scopes are used. Character state that must outlive a game lives in a
`CharacterMemory` singleton keyed by character name, or in `IPersistentStore` when it must survive a restart.
Per-call state (`WalkSession`, `FightSession`) is a plain object created by the call, not a DI scope, so a nested
walk (OpenDoorInWay → UseObject → WalkTo) gets its own session and never overwrites the outer path (map, bot-2).

## 7.4 Routines as sequences

A routine (a pick-up, a chest, a town task, a trip to level, a walk) is written as an `IAsyncEnumerable<RoutineMark>`
(`Routine`): plain `async` code that `yield return`s a mark at each point where it may be stopped, saying in a player's
words what she does next. The `RoutineRunner` runs it: at every mark it tells the panel, asks whether the routine must break
off (her life falls fast, a danger comes near, a higher wish), and if so stops pulling. Disposing the sequence runs its
`finally` blocks, so a broken-off routine leaves nothing held (the cursor, a panel) without an exception or a cancelled token.

- **Why**: each routine used to decide alone where it could be stopped (`PerilWatch` cancels a linked token mid-click),
  and composing two meant nesting their loops and their stop rules. With marks, the stop rule is the runner's, written
  once, and every routine gets it.
- **Composing**: `first.Then(next)`, `Routines.Each(items, item => ...)`, `routine.Until(done)` make a bigger routine of
  smaller ones; the marks of the parts come through, so a town visit or a levelling round is itself a routine.
- **Within a step**: a mark is a safe point between steps. A long step (a walk, a wait) still observes the host's token
  and its own `IGameClock` waits; it yields marks of its own where it can be stopped cleanly.
- **Interrupts stay exceptions** (7.2): a death, low life or being stuck still unwinds to the `GoalRunner`. Breaking
  off is for what the routine's caller decides to do instead, not for what ends the activity.
- **Migration**: the pick-up and the chests first (replacing `PerilScope`'s token), then the town visit's tasks, the
  levelling round, the walker's hops.
- **Moved so far**: the pick-up of one item (`LootCollector`) and the opening of a chest or shrine (`ShrineUser`) are
  routines run by a `RoutineRunner`, the break-off `PerilWatch.BreakOff` (her life falling fast, or the routine's threat
  near; once it has said why it keeps saying it). It is also the stop condition of the long steps not yet routines: the
  walk to the item (`IWalker`'s `until`) and the wait for the lid (`IObjectUse`'s `until`). `PerilScope` and the
  heartbeat's `PerilWatch.Beat` are gone: nothing is cancelled mid-click any more.
  The town visit is one too: `TownRoutine.Visit(context)` marks each task before it runs (its `Doing`, else its name),
  and ends the visit (the dialog, the panels, the cursor) however it stops; `RunAsync` runs it to its end.
  So is the levelling: `LevellingActivity.Rounds(level)` marks the start of each round (the errands, the choice of an
  area, the trip, the points spent), and its trip marks each long step inside it (the way there, the clearing, a lair's
  boss); a danger that drives her out ends the trip at the step it struck, and the round goes on to the next area. The
  walker's walk is one too: a mark at the head of each of its rounds (a look round, the path, a hop or a few steps),
  where the runner ends the walk once its `until` holds. Every long routine is now a sequence; the hops of one round stay
  one step (a cast follows the last at once: a mark between them would only cost time).
- **Every action a routine** (the user, 17 December 2026: "every single action ... is actually yield returned"): an
  action made of steps is a `Routine` that yields a mark before each; a leaf (one click, one cast, one key: a few frames,
  its click sent before any mark could stop it) is a one-step routine. A result comes back in a `StrongBox<T>` the caller
  gives, and the action's `Task` method (an interface that shipped keeps it) runs the routine to its end. A mark with no
  words is a safe point inside a step the panel already tells (a stride of a walk). Moved: `WalkMobility.FollowPath` (a
  mark a stride), `DefaultMovement.Move` (a mark before each way of moving tried) and the walker, whose rounds pass the
  strides through (a walk is stopped between two strides when what it was for came about), and
  `ObjectInteractor.Use` (a mark before the walk to it, each side she comes at it from and each click) and
  `NpcInteractor.OpenDialog` (the same for a talk, run as the task "talking to Akara" of the panel's tree), and the
  `Cinematics` (`WaitThroughCinematic`, `SkipArrival`, `SkipEnd`: a mark at each look and each key that skips one), and
  `Traveler.Travel` (the task "going to the Catacombs Level 2" of the panel's tree, a mark at each hop; a journey a leg
  takes first, to the town say, a task under it), a pick-up (the task "picking up the Grand Charm", a mark at the walk,
  the room made and the click) and `InventoryKeeper.MakeRoomFor` (the task "making room for a 2x2 find", a mark before
  each item dropped), and the town visit (the task "the town chores", each chore's own words a step under it), and a fight (`FightEngine.FightAsync`: the task "fighting the Flayer", a mark
  before each round, so a fight stops between two rounds, never inside a cast), and the legs of a journey (`ITravelLegSteps`
  beside the shipped `ITravelLeg`: `Take(state, took)` yields a mark before each step, "taking the red portal out of
  Tristram", a journey or a waypoint taken first nested whole; the `Traveler` takes a leg's routine when it has one, so its
  marks are the journey's), and the explorer (`LevelExplorer.Explore`: the task "exploring the Halls of Pain", a mark before
  each room or monster gone to and each place a monster was last seen), and the walk's errands (`IInterjectionSteps` beside the shipped `IInterjection`:
  "picking up on the way", "chests and shrines on the way", the belt, the buffs, the fight on the way, nested by the
  `InterjectionRunner` into the walk's own rounds), and the walk itself (`IWalkerSteps.Walk` beside the shipped `IWalker`;
  `Walks.To` nests any walker's walk, and the seam crossing, the explorer's rooms and the legs nest theirs, so a room is a
  task with the walk and its errands under it). A routine catches with `Routines.Catching` (C# allows no `yield` in a
  `try` with a `catch`). The use of an object is one too (`IObjectUseSteps.Use` beside the shipped `IObjectUse`, nested
  through `ObjectUses.Use`): the doors (`DoorService.OpenInWay`, `OpenBlocking`, `OpenBetween`), the waypoint and the
  portals of the legs nest it under "opening the door in her way", "opening the waypoint". The ways out of a stall too
  (`IStuckHandlerSteps` beside the shipped `IStuckHandler`, `StuckChain.Resolve` nested in the walk's rounds: "over a
  wall the map does not show", "backing off for her mercenary to follow"). The way into a level too
  (`WarpTraveler.EnterWarp`: each attempt's fight round her, walk up and click; its obstacles `IWarpObstacleHandlerSteps`
  beside the shipped `IWarpObstacleHandler`, "pulling the lever that opens the way"; the `AroundClearer`'s `ClearAround`
  and `ClearWayIn`), and the leg that waits in town while the computer is too busy: Navigation is done. In Combat the
  fight with one monster (`IMonsterFightSteps.Fight` beside the shipped `IMonsterFight`, nested through `Fights.With`) and
  with what is near (`INearbyFightSteps.FightNearby`, through `NearbyFights.Within`, each monster's fight nested in turn,
  the wait for her mercenary against what she cannot hurt a mark a look), nested by the walk, its errands, the explorer
  and the way into a level. The other layers followed (below), so every layer is converted.
- **Leaves stay Tasks.** What has no steps of its own (a wait for the game, as the `AreaTransitionWaiter`'s for the
  loading screen; one click, one cast, one potion; a computation beside the flow) is not a routine: the routine that calls it
  yields a mark before it, which says what is waited for.
- **One runner, and the marks tell the panel** (the user, 17 December 2026: "if everything is yield returned, can't we make
  the reporting generalized?"). A nested routine reaches the panel only through the outermost runner, so one without the
  reporter hid everything nested in it (a fight on the way was missing from the tree). Dependency injection registers one
  `RoutineRunner` with the reporter, and every class that runs routines takes it (`Runner`, set by its registration; left
  unset, one of its own). The marks are the only writer of the step: a task opened shows its name until a step of it has
  words, the step is written only when it changes, and the step from before is put back when a task, or a whole run,
  ends. The `Step = outer` lines that put it back by hand are gone where the code is a routine; those of the leaves
  (tactics, buffs, the town portal) go when their layer is converted. The hang probe's detail (the spot she walks to,
  the steps left) is `Where`, never the panel's step. The fight's tactics of steps are `IFightTacticSteps` (`Try(context, result)`; the shipped
  `IFightTactic` stays for a tactic of one action), nested in the round by `FightEngine.Tick`: 15 tactics that told the
  panel and `DoorOnLine` (which nests the door's own routine), with `ForCombatKinds` passing its inner one through. Their
  steps say what the tactic does inside the task "fighting the Flayer" ("stepping back from the Flayer"), never a unit's id. In Town the
  portal trips (`ITownPortalTripsSteps.Home(why, home)`, the task `why` with "into her standing town portal", "opening
  a town portal", "through the town portal"; `Back(destination, back)`, nesting the walk to where she came out and the
  click on the portal) are nested by the travel legs through `PortalTrips`, and the selling trip (home, the sale, room for
  the find, back) is one routine of them. The town visit (`ITownVisitsSteps.Visit(profile)`, through `TownVisits.Of`), the
  journey (`ITravelerSteps.TravelTo`, through `Journeys.To`) and the new game (`INewGamesSteps.NewGame`, through
  `NewGames.Of`: "leaving the game", "into a new game on Hell", "the new game loading", "settling into the new game")
  are routines too, so the selling trip nests the visit, the retreat to town (`Retreat.ToTown`) nests the portal home or
  the journey on foot, and the recoveries after a death (`DeathRecovery.Respawn`, `RecoverAtStart`) nest the new game. A leaf, one action in
  the game, tells the panel through the runner too: `RoutineRunner.StepAsync(doing, act, because)` is `Routines.Do` (under
  the task `because`) on the one runner, the step before it put back after, so no class writes the step itself (the steps
  out of fire and lightning, the buffs, the aura, the summons, life share, Corpse Explosion). The talk to an NPC
  (`INpcTalkSteps.TalkTo`, through `NpcTalks.To`), the mercenary's boss fight (`MercenaryBossFight.Fight`) and the boss
  kite are routines that nest their walks and fights. The quests' chain of steps (`QuestSteps`) is a list of
  routines run as one (`QuestSteps.Run()`): its journeys, walks, exploring, fights, clicks and talks nest the roles'
  routines through the quests' services (`QuestServices.Travel`, `Walk`, `Explore`, `FightNearby`, `UseObject`, `TalkTo`;
  `ILevelExplorerSteps` beside the shipped `ILevelExplorer`, through `Explorations.Of`), so every quest built from the
  chain shows its steps, in a player's words, under the quest's task. Each quest's own code is a routine too
  (`QuestActivity.Steps`, run by `RunStepsAsync`): its journeys, talks, walks and chains nested; the way to the Canyon
  of the Magi (`ArcaneSanctuary.ToCanyon`) and the Chaos Sanctuary's seals likewise. Baal's waves are one routine (`BaalWavesTactic`), its wait between waves a
  step of its own; the levelling nests its journeys, exploring and the retreat when driven out
  (`Routines.Catching<TooDangerousException>`); the gold farming's round nests its journeys, exploring, town visit and new
  game (`FarmRoles.Runner`). Nothing in the activities or quests writes the panel's step by hand any more. The goal runs each activity through its runner
  (`ActivityRuns.Of`): one that is an `IActivitySteps` (every quest is) nests its whole run, so the panel's tree goes from
  the goal down to the leaf in one piece; another is run as one step. The levelling, the gold and boss runs, the trip to the shops of the difficulty
  below, the runeword made and the levelling goal are `IActivitySteps` too. What comes before a try (the way home from a start out of
  town, the town visit) and the levelling the goal asks for are routines of `IActivityPreparationSteps`, nested by the
  goal through `Preparations`. A routine's catch names its type, `Catching<NavigationStuckException>`,
  and the rule against swallowed interrupts counts it as a `catch`. The boss fights are routines (`IBossFightSteps`
  through `BossFights.Of`, "ready for Mephisto", "fighting Mephisto"), and so is every boss tactic (`IBossTacticSteps`
  through `BossTactics.Fight`: the plain and portal-first rounds, the Council, Mephisto's moat, Diablo's seals, the
  Ancients, Baal's waves), the kill and its drop (`BossLoot.Kill`, `Take`, `GoBack`) and the reward talks
  (`QuestRewards.Talk`). In town the tasks that travel are routines (`ITownTaskSteps` through `TownTaskRuns.Of`: the round
  of other towns' shops for a runeword's base, the trip to hire a mercenary), and so are the healing
  (`ITownHealerSteps` through `TownHeals.Of`), the waypoint's activation (`IWaypointActivationSteps` through
  `WaypointActivations.Activate`, one routine where the forced and the passing activation were two copies) and the
  traveller's way to a spot (`ITravelerSteps.GoTo`, through `Journeys.GoTo`). Left as Tasks, each one step under the
  routine that calls it: `GameAgent`, the plain-await API for bot writers; the walk inside an object's use or an item's
  pick-up, and the bank opened by the town services; the movement's own hop (`WalkMobility`); the corpse pickup, run by
  the death's handler; the end of the game (`TheEnd`), whose portal click sits in a `catch`; and the way home in a
  `finally` (the mercenary's hire), where C# allows no `yield`.
- **A tree of tasks** (the user, 17 December 2026: "a dynamic tree of tasks instead of the current why ... nested tasks in
  the UI, up to maybe 10 levels of depth"): `Routines.Under(task, routine)` makes a routine one task of the tree; each of
  its marks carries the tasks it is within (`RoutineMark.Within`, outermost first), and the runner keeps one level of the
  reporter's reasons open for each, from the task's first mark to its last, closing them all when the routine ends or is
  broken off. The reasons a `Because` scope gives are levels of the same tree, so a routine and plain code nest alike. The
  panel draws the levels indented under the quest, the step at the tip, at most ten (`OverlayRenderer.MostLevels`; a
  deeper tree keeps the outermost and the innermost), a line down from each task turning into the next; each wraps to at
  most three lines, and shows only its headline, the words before its first colon (`OverlayText.Task`). First under it: each levelling trip ("levelling to 87 in the Halls
  of Pain").

## 7.5 Steps with awaited checkpoints

The yielded routines of 7.4 cost more than they gave (the user, 18 December 2026: "seems awkward"): 366 loops that only
pass marks up, 304 `StrongBox` results because an iterator cannot return, `Routines.Catching` because it cannot catch, an
interface twice over for each shipped role (`IWalker` and `IWalkerSteps`), and marks that flow up as words only, so the
runner could stop a routine but never fit something in between its steps. 7.5 replaces them; 7.4 stays while the code moves.

- **A step is plain async code** that awaits `StepScope.MarkAsync(checkpoint)` where it may be stopped. It returns its
  result, catches what it catches, and calls other steps as methods: their checkpoints are the same run's.
- **The scope is carried with the flow** (an `AsyncLocal` of the one `StepScope`): a method awaited inside a run marks in
  it without being handed anything, so a shipped interface's `Task` method gains checkpoints without a new member, and the
  `...Steps` twins go.
- **A run** (`StepScope.RunAsync`, `RunForAsync<T>`) gives a break-off rule. At every checkpoint every run it is inside is
  asked, the outermost first; the one that must stop throws a `StepBrokenOffException` (of the interrupts' family, so no broad
  catch swallows it) that only that run catches. The `finally` blocks on the way out run, as disposal ran them in 7.4.
- **Checkpoints carry facts**: `Checkpoint(Doing)` with a `StepKind` (walk, blink, attack, use, talk, item, wait), the
  unit aimed at and the spot. The panel shows the words; what runs between steps judges by the facts.
- **Between steps** (`IBetweenSteps`, registered in dependency injection, in `Order`): asked at every checkpoint before the
  next step, the place for the potion, the belt, the buffs, the mercenary's potion and what lies on the way. Not asked again
  while one runs. The survival watch keeps only the belt's key beside the lock (`architecture.md`).
- **Offered steps** (`StepScope.Offer`): a step may suggest another instead of running it; it runs at the next checkpoint
  (`Urgency.NextMark`) or once the task it was offered in is over (`Urgency.AfterTask`), under a task of its own; never if
  the run breaks off first.
- **The tree**: `using (scope.Task("fighting Mephisto"))` opens a task of the panel's tree, as `Routines.Under` did.
- **The bridge**: the `RoutineRunner` from dependency injection runs a yielded routine inside the scope (`Scope`): each of
  its marks is a checkpoint, so its break-off reaches a step awaited inside it, and what runs between steps runs at its marks.
- **Migration**: innermost first, the leaves (a click, a cast), the walk, the fight, the town, the quests; a routine's
  `Routine` member and its `...Steps` twin are retired once no caller is left. Done when `Routine` is gone.
- **One run, whatever scope marks in it**: the run's frame is the flow's, so a class with a `StepScope` of its own marks in the run it is called in: its panel, its break-offs, its between-steps (the outermost run's scope, the one of dependency injection).
- **A routine's `Until`** reaches into the awaited steps inside it: each of their checkpoints asks every `Until` around it, the outermost first, and the one that is done ends there.
- **Moved so far**: every quest (`QuestActivity.Steps` is awaited code now, a quest written as one overriding it), the act bosses' tactics and the waypoint, respec and rewards errands; the travel legs, the stuck handlers, the warp obstacles and a held-up leg, the town tasks, the runeword errand, the boss and gold runs, a boss's loot, the quest rewards and `QuestSteps` (each with a scope of its own, which marks in the run it is in); the walk and its strides (`Walker`, `WalkMobility`, `DefaultMovement`), the journeys (`Traveler`, `WarpTraveler`, `WaypointTraveler`), the doors, the exploring and the clearing round her (`DoorService`, `LevelExplorer`, `AroundClearer`, `OncomingThreatInterjection`), the preparation of an activity, the levelling and the town's round (`ActivityPreparation`, `LevellingActivity`, `TownRoutine`, `LowerDifficultyBases`); the combat (the tactics, `AreaClearer`, `BossFighter`, `MercenaryBossFight`); the pick-up, the chests and shrines, the use of an object, the talks to NPCs, the town's portal, healer, trips, mercenary and base hunt, the bag's room, the retreat, the death's recovery and the new game (each core plain async code, its `Routine` a `Routines.Do` over it); the `SeamCrosser` (its walk pulled into the run), the `Cinematics` (a checkpoint at each look and key), the `InterjectionRunner` (each errand awaited after a checkpoint; a routine errand pulled into the walk's
  run with `StepScope.PullAsync`, which opens its tasks under those open now). Every `RoutineRunner` has a scope: the one of
  dependency injection, or one of its own with its reporter.
