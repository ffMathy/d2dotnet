# Phase E: actions

(Each stage as it was planned, then what was done. Where one says *scoped*, section 7.3 has what came of it.)


## Stage 23: Heartbeat at clock waits

Turn on `ClockOptions.BeatOnWait`: every clock wait becomes a safe point, so the
End key, a death, an arrival and a stall are noticed during long waits too.

*Working:* a `behaviour:` commit. *Verify:* live: End during a town visit stops at once; a death during a
cinematic wait is handled; the watchdog shows no heartbeat gap over 500 ms in an Act 1 run.

*Done.* `D2Dotnet.Automation.World` holds `ClockOptions` (`BeatOnWait`, off by default; `BeatEvery`, 100 ms) and
`IGameClock.BeatOn(heartbeat)`, which makes the waits on the calling thread safe points of that heartbeat until its
scope is disposed (an outer one is then given back). With `BeatOnWait` a `Sleep`, `DelayAsync` or `UntilAsync` beats
it after waiting, and a wait longer than `BeatEvery` is cut into slices of `BeatEvery` with a beat between (the
slices end when the whole wait has passed, so the beats' time is inside the wait, not added to it; each slice is
shown on the thread for the idle log and moves the generation on, so the beat reads afresh). A beat is never made
more often than `BeatEvery` (the heartbeat's own `LastBeat` counts: the reads of `Bot.Player()` between short waits
add none, which keeps the cost to at most ten reads a second), never inside a beat (`Heartbeat.BeatingOnThisThread`
and the clock's own mark: a guard's screenshot waits) and never on another thread (the hover writer, the probes,
the idle log). The guard's exception ends the wait there. `WaitHeartbeat` is what a wait beats: the bot's own
`Heartbeat` (the same guards and `LastBeat`) on one read of the player, except in the two cases a wait meets and a
read of the player does not: out of a game (the menus, a load between games: a read of the player would stop the
bot with "Not in a game any more.", but a wait there is the bot's own business) and while a death is being handled
(`DeathGuard.Reported`, set by its throw and cleared by a beat that sees her alive: the death screen's screenshot
and Esc waits would otherwise throw the death again inside its handler); in both only the stop key is checked.
`HeartbeatGapMonitor` is section 7.1's watchdog: it only reads, notes when `LastBeat` falls over 500 ms behind
while she is in play, and gives `No heartbeat for 1.2 s in Step "..."` when the next beat comes (the step when the
beat went missing; out of play, a load or dead, there is no gap, and the time out of play does not start one).
`AddD2Automation` registers `ClockOptions` with `TryAdd` and gives them to its clock. In the SampleBot, `BotClock`'s
clock has `BeatOnWait` on (the `behaviour:` commit), the composition root registers its options, `BotHeartbeat`
offers `Stop` and `AtWaits`, Program.cs makes the bot's thread (the one that runs the quests, after the bot is
resolved) a safe point of `AtWaits` and starts `Bot.StartHeartbeatGapLog` (a thread reading ten times a second; in
play is in a game, alive, no load). The bots of the title screen and the character selection are not given one:
their waits are as before. Departures, and why: the safe point belongs to a thread, not to an async flow (an
`AsyncLocal` would flow into every thread the bot starts, the probes included, and beat there); `DelayAsync` and
`UntilAsync` take the calling thread's as they begin and keep it to their end, which is all the synchronous
SampleBot needs; stage 60 makes it the flow's before the first wait goes async (noted there). `IHeartbeat` gained no
member: the beat at a wait is `Beat()`, and `Heartbeat.NewContext(player)` with `HeartbeatContext(state, now,
player)` lets `WaitHeartbeat` run the guards on the read it made (a second read could find the game gone between
the two). `HeartbeatAtWaitsTests` pin the beat off by default, the beat after a wait and its rate, the beats within
a long wait and its length, a guard's exception ending a long and an infinite wait, no beat on another thread, the
scope given back, no beat inside a beat (also inside `Bot.Player()`'s), the async waits, the End key through the
bot's own pieces, `WaitHeartbeat` out of a game and during a death (a read of the player still throws it, the next
death is one again), the gap monitor's line and its out-of-play rule, `AddD2Automation`'s options and the SampleBot's
clock. Built and unit-tested only, as this run asked; no live run yet.
Deferred live check: a `--trail` Act 1 run with a town visit: End held during the town visit (a shop or stash
dialog, a long `Shop.*` or `StashPanel.*` wait) stops her within a fraction of a second with "End pressed." and exit
code 1; End held during a load between games stops her too; a death during a long wait (a cinematic, a quest giver's
speech, a portal's load; or provoke one by standing her in a fight) gives one "Died in ..." and one "died"
screenshot, Esc on the death screen with no second death thrown from its waits, then the corpse run as before; no
spurious death or stop while she saves and exits or makes a new game (the waits there are out of a game); the
"arrived in <area>" screenshots still show the new area, not a black loading screen taken earlier than before; the
log's `No heartbeat for N s in Step "..."` lines are few and each names a real blocking step (a path search, a map
generation), none over 500 ms in an Act 1 run, or each one fixed at its root; the Idle and Slow lines unchanged
against the baseline (the beats add no stretch; no "Slow: the wait in ... took" from a beat's screenshot).

## Stage 24: Survival in shadow

Cut `DrinkIfNeeded`'s decision tree (3870-3990) into `DefaultSurvivalPolicy` +
`SurvivalOptions`, verbatim. The old code still acts; the new policy is evaluated beside it and every
disagreement is logged as `Shadow survival: old=..., new=...`.

*Working:* the old code acts. *Verify:* a full Act 1-2 run with no disagreement, a forced low-life (leave the
game) and a mana-out wait among the cases.

*Done.* `D2Dotnet.Automation.Survival` holds `ISurvivalPolicy`, `DefaultSurvivalPolicy`, `SurvivalOptions` (with
`LifeByDifficulty`), `SurvivalContext` (+ `LifeReading`, `SurvivalTimers`) and `SurvivalDecision` (+
`SurvivalAction`: Continue, DrinkRejuvenation, DrinkHealing, DrinkMana, DrinkAntidote, DrinkThawing, WaitForMana,
Retreat, LeaveGame). The policy is DrinkIfNeeded's tree (Bot.Survival.cs) moved verbatim with its comments, each
read a context field, each drink or throw a decision; a drink the old code tried and that could fail (a
rejuvenation, an antidote, a thawing potion, one from the inventory) is decided by whether the context shows one to
drink; the gold farming branch (`FleeWithoutPotions`) is in it too. A decision carries what stage 25's actor needs
to keep the old state: `Need` (the potion asked for, which stamps the healing or mana time even with none to
drink), `BeltPotion` (the item, so its column; null: the inventory), `Emergency` (a rejuvenation as a way out:
stamps its time, clears the life seen) and `FleeToTown`. `SurvivalOptions` holds LeaveBelow 25/40/50, the 10 beside
her own portal in a boss's lair, 70 with an act boss and 60 with a super unique in a hit-and-run level, the fall of
20 within 2 s, the +20 curse margin, healing below 70 and mana below 30; the other numbers (1 s between potions,
3 s between rejuvenations, the ranges 10/12/15/20/25/30...) stay literals in the tree, as they were.
`AddD2Automation` registers `SurvivalOptions` and `ISurvivalPolicy` (a singleton: the policy holds no state; the
game scope of section 8 takes it when stage 40 makes profiles). In the SampleBot, `Bot` takes the policy (the
composition root's), `Bot.SurvivalShadow.cs` builds the context from the same reads (`SurvivalContextOf`: the
enemies within 30, her own portal only in a hit-and-run level, the life seen with this reading added as the tree
adds it) and evaluates it before the old tree runs (`DrinkByTheOldTree`, the old body, unchanged but for a note of
what it decided at each exit: `OldSurvival(...)`, and `throw Shadowed(new LowLife(...))`, which notes the throw and
returns the exception, so no catch was added); afterwards the two are compared on what they do, why, the potion
asked for, whether it is a way out and, for a plain potion, the belt column or the inventory; a disagreement is
logged as `Shadow survival: old=..., new=... (life, mana, monsters within 15, area)`, the same line at most once
every 5 s (all are counted). A policy that throws is logged and leaves the old tree alone. Departures, and why: the
poisoning bosses come from a delegate (`Func<MonsterId, bool>`, the game data's by the second constructor) and the
belt layout's surplus from a context delegate (`HealingSurplus`, the SampleBot's `Shop.Surplus`), because the belt
layout and the monster table have not moved; `SurvivalOptions.Melee` (section 6) is left to the stage that brings
the first melee profile (44), since no numbers for it exist yet; the old `ActBosses`/`DangerousCurses` tables stay
in the SampleBot beside the policy's own until stage 25 removes the old tree; the options are `init` records like
`ClockOptions`, so section 4.4's `Configure` example would set them with `with`. `DefaultSurvivalPolicyTests` pin
each branch (15 tests); `SurvivalShadowGoldenTests` runs the old tree with the policy beside it over every
recorded moment with her life at 100, 55, 33 and 18% and her mana at 100 and 3% (4488 checks with eight life and three mana levels agreed too; cut for time: each run takes about 0.17 s, the potions' waits real), steady, falling fast and poisoned and
cursed (a wait for mana is not run: 25 s of standing; an inventory drink is run with the inventory shown open),
asserts no disagreement and pins the policy's decisions in `Golden/Survival.txt` (1,496 checks in about 4 minutes: every one agreed; the recorded moments hold no Sorceress dry of mana, so no wait for mana came up). Built and unit-tested only, as this
run asked; no live run yet.
Deferred live check: a `--trail` Act 1-2 run (Den of Evil to the Summoner, a town visit, an act boss) with the
shadow on: no `Shadow survival:` line in the log, or each one explained and fixed at its root (a read between the
context and the old tree's own reads is the only expected source: a monster stepping into range in that instant);
a forced low life (stand her in a pack until she leaves the game: one "Life is at N% with M monsters about" and the
exit as before, no disagreement); a mana-out wait (a Sorceress emptied of mana potions with no monster near: "Mana
is at N% and no mana potion is left: waiting for it to come back.", no disagreement); potions drunk as before
(screenshots of a healing and a rejuvenation drunk mid-fight); the Idle and Slow lines unchanged against the
baseline (the shadow adds one read of the inventory and the monsters a check, under a millisecond).

## Stage 25: Survival switch

`SurvivalCheck` (the ~12 call sites unchanged) acts on the policy's decision through
`PotionDrinker` (3992-4174 and `InventoryPanel.Drink` merged: one potion path), `TopUpMana` and `DrinkSpecial`.

*Working:* the golden decisions are equal. *Verify:* live: potions mid-fight, a rejuvenation, an antidote, a
retreat at 70% with an act boss; a screenshot of each.

*Done.* The old tree (`DrinkByTheOldTree`) and the shadow (`Bot.SurvivalShadow.cs`) are gone. `DrinkIfNeeded` keeps
its repair and mercenary parts and calls `SurvivalCheck.Check` (the ~12 call sites unchanged). In
`D2Dotnet.Automation.Survival`: `SurvivalCheck` evaluates the policy and does what the tree did around its decisions,
verbatim, with the same log lines: the life seen (`VitalsHistory`, the old `_lifeSeen`, also read by the Diablo
fight; nothing added while gold farming dry, as before), the big blow's line and proof, the states line (when the
tree would have reached it: past the ways out and the one-potion-a-second gate), each drink, the wait for mana, and
`LowLifeException`/`NeedTownException` thrown with the decision's reason; the potion asked for marks its time
(`Need`), a way out's rejuvenation clears the life seen, a flight from a fast fall marks its minute. `PotionDrinker` is
the one potion path: `DrinkFromBelt` (the column's key), `DrinkFromInventory` (`InventoryPanel.Drink` merged; that
stays as a forwarder), `Drink` (belt else inventory: `DrinkRejuvenation` and `DrinkSpecial` merged), and the times of
the last potions (`_lastPotion`, `_lastHealing`, `_lifeAtHealing`, `_lastMana`, `_lastRejuvenation`, `_lastAntidote`,
`_lastThawing`, `_lastFleeToTown`, out of `Bot`). `TopUpMana` stays on `Bot` (it fights and calls `DrinkIfNeeded`,
not moved) and drinks through the drinker. What the check still reads through the bot (the context's read, the
player, the enemies, a big blow's surroundings and proof) is the seam `Migration.ILegacySurvival`, implemented in
`Bot.SurvivalCheck.cs`. `LowLife` and `NeedTown` are now aliases of the library's `LowLifeException` and
`NeedTownException` (section 7.2, derived from `AutomationInterruptedException`; every catch of the SampleBot
filters `BotStopped` or names them, so none catches differently). `Bot.DangerousCurses` forwards to the policy's
table; `FleeWithoutPotions` went (the policy holds it). Departures, and why: a drink the policy chose that cannot be
drunk after all (the potion gone between the read and the drink, which the old tree answered by going on down its
branches) is decided again on a new read, up to three times, and a potion's time is marked only once it is acted on,
so the second decision sees the times the old tree's later branches saw; the log lines go through `[LoggerMessage]`
in the same words. `SurvivalSwitchGoldenTests` (the shadow test turned round) run the check over every recorded
moment at the same lives, manas and modes: the policy's decisions are the 1,496 pinned at stage 24 (unchanged
`Golden/Survival.txt`), and at every one the check acted on exactly that decision: the belt key of the potion's
column, or a right click in the inventory, or the interrupt with the decision's reason (1,496 of 1,496, about 3.5
min); `VitalsHistoryTests` pin the history. Built and unit-tested only, as this run asked; no live run yet.
Deferred live check: a `--trail` run through fights (Act 1-2, then an act boss): potions drunk mid-fight from the
belt ("Life N%, mana M%: drinking from belt column C.") and from the inventory with a full belt; a rejuvenation as a
way out ("a rejuvenation potion (...)"); an antidote at Andariel or a poisoned spider ("poisoned: drinking an
antidote."); the retreat at 70% with an act boss through her standing portal (NeedTown "with a boss near"); a forced
low life leaving the game (LowLife, same message as before); a Sorceress's wait for mana; `TopUpMana` before
Mephisto's moat; a screenshot of each, the potion seen used in the belt, and the Idle and Slow lines unchanged against
the baseline (no new "DrinkIfNeeded" or "InventoryPanel.Drink" wait).

## Stage 26: Session and death

`GameSessionManager` (GameSession.cs) with **one** `NewGameAsync` path and
`IGameLifecycleHandler`s (corpse pickup before leaving and after entering, rebinding) replacing the six direct
exits (Bot.cs:213, 229, 436; CorpseGuard.cs:85/93; CountessRunesQuest.cs:75; GoldFarmQuest.cs:114;
Program.cs:1804). `GameEntry` from Program.cs (title screen, offline character, enter game). `DeathRecovery`,
`CorpseRecovery` + `ICorpseStore`, `Retreat` + `RetreatOptions`, and `NewGameFallbackBudget` (still once per
process).

*Working:* each old site calls the one path; clearing `_portalArea` on every path is a separate `behaviour:`
commit. *Verify:* live: a death and corpse recovery, an exit-and-retry, a cold start.

*Done.* In `D2Dotnet.Automation.Session`: `GameSessionManager.NewGame` is the one new-game path (GameSession.NewGame
moved verbatim: Save and Exit with its 45 s of tries and the death while leaving, Play, the waits, the same log lines),
with `NewGameOn`, `StartFromCharacterSelection` and `LeaveForOnlineSelection`; `GameEntry` holds Play and the
difficulty choice, the clicks and waits, the offline character's selection, the start from the character selection
and Program.cs's title screen (`PassTitleScreen`); `IGameLifecycleHandler` (`Order`, `BeforeLeaving`,
`AfterEntering`, with a `GameLifecycleContext` of `GameEntryKind` and difficulty) and `NewGameFallbackBudget` (once per
process, as `_newGameForRoute` was). In `D2Dotnet.Automation.Survival`: `CorpseRecovery` (CorpseGuard over
`ICorpseStore`), `CorpsePickupHandler` (NewGame's two corpse checks, order 200, only around a new game as before),
`DeathRecovery` (`ComeBack`, `Respawn`, and CorpseGuard.Recover as `RecoverAtStart`), `Retreat` + `RetreatOptions`
(the hit-and-run levels, the 3 and 10 minute window; `_retreating`, `_lastRetreat`, `_avoided`, `QuickReturn` are its
state). Seams `ILegacySession`, `ILegacyDeath` and `ILegacyRetreat` are implemented in `Bot.Session.cs`; the SampleBot's
`SkillKeysOnEntry` handler (order 100) binds the skill keys again after every entry, as both old paths did. Every old
site calls the one path (the route's fallback, ExitAndRetry, Respawn, the corpse at the start, the Countess's runs,
gold farming, `--new-game`, the quests' and levelling's new games, the next difficulty); GameSession.cs and
CorpseGuard.cs are gone, their callers changed; Bot's `ComeBackFromDeath`, `Respawn`, `Retreat`, `IsAvoided` and
`QuickReturn` forward. `AddD2Automation` registers `RetreatOptions` and the budget. The `behaviour:` commit adds
`ForgetPortalOnNewGame` (order 0: the portal's area forgotten before leaving and after entering, on every path;
ExitAndRetry's own clearing goes; stage 27's `PortalTracker` takes it over). Departures, and why: the path is
synchronous (`NewGame`, not `NewGameAsync`): the async conversion of Session is stage 63's; `IDeathPolicy` and
`IRetreatPolicy` (section 5.4) are not made, since each has one policy today (principle 6: options first, an interface
with the second); the handlers are told how she came in (`GameEntryKind`), because the corpse checks ran only around
a new game and the key binding after both, and doing the corpse after a start from the character selection would
change behaviour; the log lines go through one `[LoggerMessage]` per class carrying the old words unchanged; the times
come from the clock's `TimeProvider` (the system's in the bot, so the same). Tests: `RetreatTests`,
`CorpseAndDeathTests`, `NewGameFallbackBudgetTests` (21, green). Built and unit-tested only, as this run asked; no
live run yet.
Deferred live check: a `--trail` run with a death (forced low in a level, or a boss): "Died in X. Pressing Esc...",
"A corpse to pick up (died in X)", "A new game, for the corpse to come to town.", "In a new game: seed ...", the
skill keys bound, the corpse picked up ("The corpse is picked up: all her gear is back (N items).") and a screenshot of
each; a LowLife exit-and-retry ("... Leaving the game to try again.") and the town visit after it with no portal back
to the old game's area looked for; a retreat by portal and a second one within 3 minutes avoiding the area ("X:
retreating from it twice in a row; avoiding it for ten minutes."); a cold start from the title screen and from the
character selection ("Past the title screen", "At the character selection: starting a game on D."), and the corpse at
the start (a run started dead or with corpse-pending.txt set); the Idle and Slow lines unchanged against the baseline
(no new wait named GameSession.*, ComeBackFromDeath or CorpseGuard.*).

## Stage 27: Town portals

`TownPortalService` (TownPortalHome, EnterTownPortal, OwnPortalHere, OpenPortalHere,
ReturnThroughPortal, TakePortalBack), `PortalTracker`, `ArrivalOptions` (the ambush rule).

*Working:* forwarders. *Verify:* live: a portal home and back from a fight, an ambush on the return.

*Done.* In `D2Dotnet.Automation.Town`: `TownPortalService` holds Bot.Portals.cs's TownPortalHome, EnterTownPortal,
OwnPortalHere, OpenPortalHere, ReturnThroughPortal, TakePortalBack, ClearOfPortalArrival and CastTownPortal, moved
verbatim with their comments and log lines (through one `[LoggerMessage]`); `PortalTracker` is the area of the portal
left standing (was `_portalArea`) and is itself the lifecycle handler of order 0 that forgets it before leaving and
after entering, so stage 26's `ForgetPortalOnNewGame` went; `ArrivalOptions` holds the ambush rule (5 within 10, or a
super unique or an act boss, `AmbushBosses` = the old `Bot.ActBosses`; the portal read again 4 x 250 ms within 12) and
ClearOfPortalArrival's numbers (a boss within 15 or 4 within 8; 18 from a boss, 8 from the rest; a hop of 24, a path of
40, 12 steps on foot), with the two rules as `IsAmbush` and `NeedsClearing`. (The ambush rule is gone since
2026-12-14: her own portal closes as she comes back by it, so there was never one to go back through; `AmbushBosses`
count as bosses beside the portal.) The hit-and-run levels and the avoided
areas are the `Retreat`'s (stage 26). What the service still borrows from the bot is the seam
`Migration.ILegacyTownPortal` (the player and the town, the act map's route length, UseObject, the click through
memory with its recording, the loading screen and the wait for an area, DrinkIfNeeded, ClearCursor, ClosePanels, the
fights' reads, Teleport, the walk, CanCast, Aim, Failure and Proof), implemented in `Bot.Portals.cs`, whose members
now forward (`ForgetPortal`, `TakePortalBack`, `TownPortalHome`, `OwnPortalHere`, `OpenPortalHere`,
`ReturnThroughPortal`). `AddD2Automation` registers `ArrivalOptions`; Program passes them to the bot. Departures, and
why: TakePortalBack's test of the portal's worth is the pure `TownPortalService.WorthTakingBack` (same order: the
portal in town read last, only when the rest holds), so it can be pinned; the times come from the clock's
`TimeProvider` (the system's in the bot, so the same); the step and the reason go through `IActivityReporter`, which
`Bot.Step` and `Bot.Because` already forwarded to. Tests: `TownPortalTests` (29, green: the tracker and its handler,
the options' defaults against the bot's tables, the ambush and clearing rules, the worth of the portal back, and the
service's TakePortalBack, ReturnThroughPortal, OwnPortalHere and TownPortalHome over a faked game). Built and
unit-tested only, as this run asked; no live run yet.
Deferred live check: a `--trail` run with a portal home from a fight ("The town portal is up after N s.", "Town portal
open N ms after the first key.", "Into the town portal: in after N s, N clicks, portal modes [...]") and back through it
("Back to X through the town portal." with no idle stretch), an act boss's standing portal ("A town portal opened in X,
left standing as the way out.", then "To her town portal standing at ..." on the retreat and "Back to X through her
town portal."), an arrival beside the boss stepped clear of ("Out of the portal beside X (N away): teleported clear to
..."), and an ambush on the return in a lair ("Back through the portal into N monsters waiting at it: ...", the proof
"a pack at the portal"); after a new game no "Back to X through the town portal." for the old game's area; a screenshot
of each, and the Idle and Slow lines unchanged against the baseline (no new wait named TownPortalHome,
EnterTownPortal, CastTownPortal, OpenPortalHere or TakePortalBack).

## Stage 28: Mobility

`TeleportPlanner` (NextTeleport, CanTeleportBy, TeleportHop/Reach/Across, `_badLandings`,
`_noTeleportPath`; 4358-4453), `TeleportMobility` (TeleportTo, TimedTeleport, hop telemetry), `WalkMobility`
(FollowPath 1785-1876, MoveTo 1944-1965) and `IMovement`. `CastTiming` keeps `CastMs = 550` for the Sorceress
in this stage.

*Working:* `Bot.TeleportTo/MoveTo/FollowPath` forward. *Verify:* the `NextTeleport` golden tests; live travel
through Act 1, the Arcane Sanctuary and the Durance with hop telemetry equal to the baseline.

*Done.* In `D2Dotnet.Automation.Movement`: `TeleportPlanner` holds Bot.Teleport.cs's CanTeleportBy and NextTeleport with
the teleport path followed, the target with no way by teleport (`_noTeleportPath`) and the landings that did not move
her (`_badLandings`), moved verbatim with their comments; its numbers are `TeleportOptions` (Hop 18, Reach 40, Across
34, at a landing within 4, no path remembered 10 s, a last hop under 8 walked). `TeleportMobility` holds TeleportTo and
TimedTeleport with the hop telemetry and the trip's summing-up line (`EndTrip`, was in Bot.WalkToCore's `finally`);
`CastTiming.Cast` is the old `CastMs` (550 ms). `WalkMobility` holds FollowPath and MoveTo, the path walked last for the
overlay (`Route`, `RouteAt`, `ShowRoute`), `TileSubtiles` and `StepLength`. `IMobility` (Kind, RequiredSkills,
CanCrossHiddenWalls, CanUse, Score, MoveTo over a `MoveContext` of the player and whether she flees), `MobilityKind`,
`IMovement` (Can, MoveTo, Escape) and its default `DefaultMovement` (the best usable mobility by score, the next tried
when one does not move her; MoveTo is QuestsAct3's form, already within 3 or a teleport else a walk along the paths;
Escape the fight's, a teleport with the fight's mana too else a straight run) are ready for stage 29. What the movement
still borrows from the bot is the seam `Migration.ILegacyMovement` (the player, CanCast, SkillKeyFailed, Aim and the
window's ToScreen, NoteFirstMove, DrinkIfNeeded, GridHere, Enemies, the hit noted while walking, StallFlags, the input
watched at a step's start and told at a stall, ClosePanels, WalkTo), implemented in `Bot.Teleport.cs`, whose members
now forward (`TeleportTo`, `TimedTeleport`, `NextTeleport`, `TeleportRoute`, `TeleportHop`, and Bot.Walk.cs's
`FollowPath`, `MoveTo`, `Route`); `TeleportTravel` stays the bot's (it reads the retreat). `AddD2Automation` registers
`TeleportOptions` and `CastTiming`; Program passes them to the bot. Departures, and why: the steps stay synchronous like
every step round them (as `IUnitTargeter` did), so `IMovement` has `MoveTo`/`Escape` for section 5.3's
`MoveToAsync`/`EscapeAsync`, and `IMobility` has a one-go `MoveTo` instead of `Plan`/`StepAsync` (the per-hop planning
is the Walker's until stage 30); the class is `DefaultMovement`, not `Movement`, as a type named like its namespace is
ambiguous; NextTeleport hands the walk the way ahead (was its write of `_walkPath`) through an out parameter, which the
bot's forwarder writes; the hook's call counts and the window are the Windows project's, so the stall's input
diagnostics go through the seam's `WatchInput`; the times come from the clock's `TimeProvider` (the system's in the
bot, so the same), the `Timed` block's Slow line is logged by the planner in the same words, and the place in the walk
goes through `IActivityReporter.Where`, which `Bot.Where` already forwarded to. Tests: `MovementTests` (the options
against the bot's numbers, CanTeleportBy's reach and the bottom panel, NextTeleport's first landing, route, way ahead,
path followed on, short last hop, 10 s without a path and a rejected landing; TeleportMobility in town, without the
mana or a key, fleeing, the key bound again, the aim and the raw aim, the failed cast's 1.5/0.8 s, the animation waited
out and the trip's line; WalkMobility's run, its 0.4 s stall, a path followed to its end, a fight ending a step, the
stall's lines and Space, the hit noted; DefaultMovement's choices), green; `DecisionGoldenTests.Teleport_decisions`
(Golden/Teleport.txt) now asks the planner and is unchanged. Built and unit-tested only, as this run asked; no live
run yet.
Deferred live check: a `--trail` run of travel through Act 1 (the Cold Plains to the Tamoe Highland), the Arcane
Sanctuary and the Durance of Hate: "Teleport path to X: N hops (...)" and "Teleported N times on the way to X: a cast
N s, between hops N s, N casts that did not move her (N s)." with the cast and between-hop times equal to the
baseline's, no new "No Teleport: cast at ... but she did not move" or "The teleport to X did not move her" lines over
the baseline, a walk in town and a walk stall ("Walk stalled at ...", then "Walk stalled: the game's reads since the
step began: ...") logged as before, the overlay's walking and teleport routes still drawn; screenshots of a hop, a
landing past a wall and the Durance; the Idle and Slow lines unchanged against the baseline (no new wait named
TeleportTo, TimedTeleport, FollowPath or MoveTo, and "Slow: finding the teleport path" no more often).

## Stage 29: One teleport-else-walk

Replace the 7+ copies in Bot.cs and the one at QuestsAct3.cs:236-243 with
`IMovement.MoveToAsync`/`EscapeAsync`, one copy per commit.

*Working:* each copy's fallback is the default. *Verify:* per commit, a live run that passes that copy (a dodge,
a boss kite, the moat).

*Done.* The copies took four shapes, so `IMovement` gained `Move(MoveRequest)` (returning the `MobilityKind` that moved
her, or null) beside `MoveTo` and `Escape`: `MoveRequest` has `To` (the walk's spot), `CastTo` (a blink's or dash's
spot, when farther), `Fleeing`, `Quick` and `Straight` (null: as fleeing says, which said both before; `MoveContext`
gains them as `IsQuick`/`IsStraight`, which `TeleportMobility` and `WalkMobility` now read), `OnFootFirst`, `Cast`
(false: on foot only) and `Trying` (told before each mobility is tried). `DefaultMovement.Move` asks each mobility's
`CanUse` when it comes to it (the copies asked `CanCast` only after their walk failed). One copy per commit, eight in
all: QuestsAct3's private `MoveTo` (the moat) is `IMovement.MoveTo`; `StepOutOfFire` and `DodgeLightning` are `Escape`;
the fight's boss kite is `Move` with the far spot as `CastTo`, fleeing, not quick, its "teleported/walking" line said
after a teleport and before a walk through `Trying`; the way to a clear shot and round a wall are `Move` with
`OnFootFirst`, straight and quick (round a wall's landing along the path found before the walk, `Cast` false without
one); the step back from a pack is `Move` with the hop 16 steps on as `CastTo`, `Cast` only past 4 steps, quick and
straight; and `TownPortalService.ClearOfPortalArrival` (moved at stage 27) is `Move` with the safe spot as `CastTo`,
quick and straight, the service taking the `IMovement` and `ILegacyTownPortal` losing `CanCast` and `MoveTo`.
Departures, and why: synchronous `Move`/`Escape`, not `MoveToAsync`/`EscapeAsync` (stage 28's reason); without the
mana for a cast the teleport is not tried, so `TeleportTo`'s "No Teleport: not the mana for it" line is no longer
logged before such a walk (the moat, the boss kite); the step back's `canHop` is now the teleport's `CanUse` with her
read at the move, not at the round's start (`canHop` stays for the kite limit). Left as they are, as they are not
"teleport, else walk": the curse's and Diablo's beam's teleports (no walk after), the approach's teleport after two
walks in a row that got her nowhere (it spans rounds of the fight), the stuck chain's teleport over a hidden wall
(stage 31) and the walk's hops (`TeleportTravel`, stage 30). Tests: `MovementTests` gains six over `Move` (the kind
returned, the boss kite's two spots and its walking line, the step back's `Cast`, `OnFootFirst`, `MoveContext`'s
defaults, `TargetFor`), 40 green; `TownPortalTests` (green). Built and unit-tested only, as this run asked.
Deferred live check: a `--trail` run that passes each copy: standing in fire ("Standing in fire at X: out to Y." then a
teleport or a run out) and a lightning dodge ("Lightning at her (...): out of its way to X."); a boss kite (Andariel or
Duriel: "<boss> at N: teleported to X, N from it (mana N)." and, with her mana low, "walking to" said before the walk);
the step back from a pack ("Stepped back from ... teleported/walked in N ms") with the hop only past 4 steps; a clear
shot and round a wall ("Could not walk to a clear shot at X: teleported to Y." only after a walk that did not move her);
an arrival out of a portal beside a pack or boss ("Out of the portal beside ...: teleported clear to X."); and the moat
(Act3TheGuardian: the bait, the stand and the lure as before, Mephisto killed); screenshots of a dodge, a boss kite and
the moat; the Idle and Slow lines unchanged against the baseline.

## Stage 30: Walker and interjections

`WalkToCore` (1201-1525) becomes `Walker` + `WalkSession` (per call) + the
interjections (OncomingThreat, Loot, ShrineAndChest, BeltRefill) in the same order and at the same points; the
re-entrancy flags go. Path caching and the danger cost stay inside `Walker`.

*Working:* `Bot.WalkTo` forwards. *Verify:* live: a walk through the Black Marsh with chests, shrines and a pack
on the way; Idle/Slow equal to the baseline.

*Done.* In `D2Dotnet.Automation.Navigation`: `Walker` holds Bot.Walk.cs's WalkTo and WalkToCore, moved verbatim with
their comments, with the path kept while she is still on it (1.5 s), the danger cost of a retreat (`Danger`), the way
round monsters on the way (`MonstersOnWay`, both now public statics over positions for the tests) and Bot.Teleport.cs's
NextTeleport (its write of `_walkPath` is the session's). `WalkSession` is the state of one call: `Target`, `What` and
`Words` (was `_walkingToName` and `WalkingWords`), `Path` (was `_walkPath`, read by the fight's `MonsterToFight` through
`Walker.Current`), `LastPath`/`LastPathAt` and `Failures`; `Walker.Current` is the innermost walk, put back to the outer
one when a walk inside it ends (so a pick-up's walk no longer overwrites the outer path), and `WalkingTo` is its target.
The hit noted on the way is the walker's (`HitWhileWalking`, was `_hitWhileWalking`; `ILegacyMovement.NoteHitWhileWalking`
forwards to it). The chores at each step are `IInterjection`s run by an `InterjectionRunner` at the same point (fighting
and not travelling by teleport) and in the same order: `OncomingThreatInterjection` (100: the monsters coming at her
first, then the fight on the way), `LootInterjection` (200), `ShrineAndChestInterjection` (300, the shrines alone when
travelling by teleport) and `BeltRefillInterjection` (400, not then), each with the step line and Slow line it had.
`InterjectionContext.TravellingByTeleport` is asked once a step, when first wanted, so the shrines and the belt go by one
answer as they did in one if/else. `NavigationStuckException` (World) is the walk's Stuck; the SampleBot's `Stuck` is a
global alias of it, as `BotStopped` is. What the walk still borrows from the bot is the seam `Migration.ILegacyWalk`
(Describe, ClearCursor, the rooms passed while exploring, TeleportTravel and the travel flag, the fight's reads and
FightNearby, MonsterToFight, the class's Meteor, PickUpNearby, UseNearbyObjects, RefillBeltWhenQuiet, the stuck doors,
OpenDoorInWay, the door being opened and a blocking door opened, the screenshot), implemented in `Bot.Walker.cs`, which
builds the walker and its four interjections; `Bot.WalkTo` and `Bot.WalkingTo` forward. Departures, and why: `Run`, not
`RunAsync` (stage 28's reason: the steps stay synchronous); OncomingThreat and the fight on the way that follows it are
one interjection, as they shared one Slow line ("looking for a fight on the way") and the player read between them;
"never nested" is per interjection (one is never started while it runs, which was `_usingObject`, now gone), not "no
interjection inside another", which would have stopped the fight and the pick-up on the walk to a chest; the doors'
`_openingDoor` stays the bot's until the `DoorService` of stage 31, as the doors and the way out of a stall (a door, a
hidden wall, the mercenary, a side step, giving up) are stage 31's and stay inline in the `Walker`, verbatim; the times
come from the clock's `TimeProvider` (the system's in the bot, so the same) and the lines go through `[LoggerMessage]`
in the same words. Tests: `WalkerTests` (the walk in words, the runner's order, a skipped one, never inside itself but
the others run there, one that throws not left running, the four defaults' order, calls and step lines on foot and by
teleport, the oncoming fought first from 25, travelling only what is worth it unless hemmed in, a hit fought back once,
a walk where she stands, a walk inside a walk with its own session keeping the outer hit, a new walk forgetting an old
hit, no path is Stuck, the danger cost, the monsters on the way gone round in the open and fought through in a
corridor), green. Built and unit-tested only, as this run asked.
Deferred live check: a `--trail` run of a walk through the Black Marsh (and the Tamoe Highland) with chests, shrines
and a pack on the way: the pack fought ("N coming at her along the way ahead: fighting them first." where one comes
head on), the chests opened and their drop picked up ("Opening a ...", one chest at a time, never two in a second), a
shrine used, the belt refilled, the panel's step lines "walking to ... (picking up)", "(chests and shrines)",
"(refilling the belt)" as before and named as a player would; a trip by teleport (the Durance or the Flayer Jungle)
with only shrines taken between hops and "Teleported N times on the way to X: ..." at its end; a walk on a retreat
keeping off monsters; a stall ("Blocked at X: going round.", a door "Blocked by a ...: opening it.") as before; no
"Hit while walking" in a new game's first walk; screenshots of a chest, a shrine and the pack; the Idle and Slow lines
equal to the baseline (no new "Slow: looking for a fight on the way", "picking up on the way", "chests and shrines on
the way" or "finding the path to" over it).

## Stage 31: Stuck chain, doors, warps, seams

The `IStuckHandler` chain (Door, HiddenWall, MercenaryInWay, Sidestep,
GiveUp), `DoorService`, `WarpTraveler` + `IWarpObstacleHandler` (933-1097), `SeamCrosser`, `LevelExplorer` and
`IAreaTransitionWaiter` (WaitWhileIn, WaitForArea).

*Working:* forwarders. *Verify:* live: the Tower Cellar, the Durance, a lever warp, a hidden wall.

*Done.* In `D2Dotnet.Automation.Navigation`, each moved verbatim with its comments and log lines: `IStuckHandler` and
`StuckChain` hold WalkToCore's else-ifs after a step that did not get her on, as `DoorStuckHandler` (100: a closed door
within 6, "Blocked by a X: opening it."), `HiddenWallStuckHandler` (200: teleported over a wall the map does not show,
with Teleport and the mana; back at the same wall it is blocked on the map, a third time the Stuck; the spots are the
session's `OverWalls`, was a local), `MercenaryInWayStuckHandler` (300: straight back for him to follow, its 800 ms
kept, the spot ahead not blocked; `BackOff` is a public static), `SidestepStuckHandler` (400: the spot ahead blocked,
a random free side step) and `GiveUpStuckHandler` (1000: the tenth failed step, a screenshot and the Stuck); the
Walker counts the failure and asks the chain. `DoorService` holds Bot.OpenDoorInWay (`OpenInWay`), the door that blocks
a walk (`OpenBlocking`), Bot.Fight's door between her and a monster (`OpenBetween`, with `CanTry`), ClosedDoorOnLine,
the doors that would not open (was `_stuckDoors`) and the door being opened (`Opening`, was `_openingDoor`); the
walk's seam lost its four door members. `WarpTraveler` holds Bot.TakeWarp (`Take`, with the ways in that failed, was
`_failedWarps`) and EnterWarp; what is in the way of a warp's click is the `IWarpObstacleHandler`s, tried at the same
point of each attempt in the same order: `LeverWarpObstacle`, `CoverWarpObstacle` (a trap door or stairs over it, a
door on it after a click that did nothing), `StandingOnWarpObstacle` and `PortalOverWarpObstacle` (the aim past a town
portal, `WarpContext.AimAt`). `SeamCrosser` holds CrossSeam (`Cross`), SeamWalkable (`IsWalkable`), MainRegion and
DistanceToOtherLevel with their caches (the seams that failed, `_failedSeams`, stay the travel's for stage 32).
`LevelExplorer` holds ExploreLevel (`Explore`), RoomCentre and the spots passed (was `_passed`; the walk's
`NotePassing` forwards there). `IAreaTransitionWaiter`/`AreaTransitionWaiter` holds WaitWhileIn, WaitForArea and
WaitWhileLoading, and is injected into `TownPortalService`, `GameSessionManager` and `DeathRecovery` in place of the
seams' members (`ILegacyTownPortal`, `ILegacySession` and `ILegacyDeath` lost them). What these still borrow from the
bot is the new seam `Migration.ILegacyNavigation` (the act's map, the retreat flag, UseObject, the click on a unit
through ClickTargets, ClearAround, Failure, the mercenary's kind and the repairs trip, the last moved out of
ExploreLevel verbatim as `RepairTripIfDue`), implemented in `Bot.Navigation.cs`, which builds them all; the bot's
members (EnterWarp, TakeWarp, CrossSeam, SeamWalkable, ExploreLevel, RoomCentre, WaitForArea, WaitWhileLoading,
ClosedDoorOnLine) forward. Departures, and why: `Try`/`Clear`, not `TryAsync`/`ClearAsync` (stage 28's reason: the
steps stay synchronous); GiveUp is tried last as planned where the else-if tried it first, which is the same (the
others act only on every third failure, the tenth is not one, and a handler that clears the failures resets them to
0); the mercenary and the side step, one if/else block, are two handlers with the lines each said; an obstacle
handler returns a `WarpObstacleOutcome` (on to the click, the attempt over, through the warp) where the code went on,
continued or returned, not a bool; "Entering X (the warp at ...)" is said after all the obstacle handlers, so the
town portal's "aiming at ..., past it" line now comes just before it instead of just after; the times of the waits
and the exploring come from the clock's `TimeProvider` (the system's in the bot, so the same). Tests:
`StuckDoorsWarpsTests` (the chain's order; nothing done but every third failure; the tenth gives up with a
screenshot; a door within 6 opened and said, with `Opening` set meanwhile; a door further off left for the side step;
no teleport over a wall without the mana and the spot ahead blocked; the mercenary not blocked on the map; backing
off straight back, else the farthest side; a door on the way opened, one that does not open stuck and not tried
again, one off the way or open left alone; the door between her and a monster blocking the line; the door on the line
within 2; the obstacles' order; the lever pulled with its 1.5 s; the cover found, a door on the warp only after a
failed click; the aim past a portal; the distance to the next level; a seam walkable or walled off; a room's middle;
the waits: an area reached with its 300 ms, a deadline, a loading screen keeping it going, standing still after a
click that did nothing, the loading screen's 300 ms then 200 ms), and `WalkerTests` over the default chain, green.
Built and unit-tested only, as this run asked.
Deferred live check: a `--trail` run through the Tower Cellar (a door opened on the way: "Opening a X at P.", and
the stairs down and up taken: "Entering TowerCellarLevelN (the warp at ...)"), the Kurast Sewers (the lever:
"Pulling the lever at ... that opens the way to SewersLevel2Act3." and the stairs entered after it), a trap door
(the Ancient Tunnels' or the Lost City's: "Opening the TrappDoor ... over the warp", "Entering ... through the
TrappDoor"), the Durance of Hate (a hidden wall: "Blocked: teleported over it to ...", and "Back at the same hidden
wall" if it comes back, never stuck for minutes), a seam crossed on foot (the Cold Plains into the Stony Field, the
Monastery Gate's "Crossed into ... instead of ..." when it happens), a level explored room by room ("X: room N of M"
lines, the repairs trip as before), a stall gone round ("Blocked at X: going round.", "Her mercenary is in the way:
backing off for him to follow." in a doorway) and a door between her and a monster in a fight ("A closed ... is
between her and ...: opening it."); screenshots of the door, the lever, the warp taken and a stall; the panel's step
"walking to the way into X" as before; the Idle and Slow lines equal to the baseline (no new WaitForArea,
WaitWhileIn, EnterWarp or WalkToCore stretch over it).

## Stage 32: Traveler

`Travel` (343-485) becomes `Traveler` + the `ITravelLeg` chain in the same precedence;
`IWaypointRegistry` over the waypoint store; `UseWaypoint` on `WaypointPanel`.

*Working:* `Bot.TravelTo` forwards. *Verify:* live: every act's waypoints, Tristram by the Cairn Stones, the
Canyon, the River of Flame, the Worldstone Keep.

*Done.* In `D2Dotnet.Automation.Navigation`: `Traveler` holds Bot.TravelTo and Travel's loop (40 hops at most, where
she stands and where she came into the level read at each hop, "No route from X to Y." when no leg takes her on), and
the travel flag (was `_travelling`: `Travelling`, set by `TravelTo` and by `AsTraveller()`, which the bot's `GoTo` uses;
the fight's and the walk's reads forward to it). Each branch of the loop is an `ITravelLeg`, moved verbatim with its
comments and lines and tried in the same precedence (`Order`): `CrossActLeg` (100: to this act's town, then its
waypoint to the other act's), `ArcaneSanctuaryLeg` (200: to the Palace Cellar's third level, then its portal),
`ActivatePassingWaypointLeg` (300: the level's waypoint activated, never ending the hop), `TownPortalHomeLeg` (400: to
town from more than a level away with 3 scrolls kept), `PortalBackLeg` (500), `WaypointShortcutLeg` (600), `RouteLeg`
(700: the route over walkable seams and warps, a stuck step home by portal with the warp or seam noted and the portal
forgotten, `_portalAfterStuck` its own), then the fallbacks when no route leads there: `RedPortalLeg` (800),
`NoRoutePortalHomeLeg` (810), `WaypointHomeLeg` (820) and `NewGameLeg` (830, the process's one new game). `TravelState`
is a hop (where to, fight, here, entry, the hop, the act's town, and `TravelFirstTo` for a journey inside it, which was
the recursive `Travel`). `WaypointTraveler` holds Bot.Waypoints.cs's ActivateWaypointHere, ActivateWaypoint,
TakeWaypointTowards (its choice `WaypointTowards`, a `WaypointChoice`, asked without acting), UseWaypoint and
PresetWaypoint. In `World`: `IWaypointRegistry`/`WaypointRegistry` holds what the character has (KnownWaypoints per
difficulty, HasWaypoint, HasBeenInAct, WaypointsOf, RememberWaypoint and the forgetting) over `IWaypointStore`.
`NavigationMemory` holds the seams, stuck warps and waypoints that failed her (was `_failedSeams`, `_stuckWarps`,
`_failedWaypoints`), kept for the run as they were. `TownPortalService` is an `ITownPortalTrips` (the scrolls carried,
home, back, the portal forgotten) and `WaypointPanel` an `IWaypointMenu` (Choose, CloseIfOpen), so the legs and the
waypoints depend on those; `ILegacyNavigation` gained `CloseDialog` (the waypoint that did not take her). The bot
builds them in `Bot.Navigation.cs`; `TravelTo`, `Town`, `ActivateWaypointHere`, `ActivateWaypoint`, `HasWaypoint`,
`HasBeenInAct`, `WaypointsOf`, `RememberWaypoint` and `UseWaypoint` forward (the private `TakeWarp`, `SeamWalkable`
and `CrossSeam` forwarders went with their one caller). Departures, and why: `UseWaypoint` is the
`WaypointTraveler`'s, not `WaypointPanel`'s, because it walks to the waypoint and clicks it (L3 work an L2 panel may
not do; the panel keeps the menu's clicks); a leg is `bool TryTravel(TravelState)`, not `TryPlan(state, out step)`,
because a leg may try and fail (a portal home that did not open) and fall through to the next as the code did, which a
plan cannot say, and the steps stay synchronous (stage 28's reason); the plan's "SpecialEntrance (Arcane Sanctuary,
Tristram, Canyon)" is only the Arcane Sanctuary's portal, the one entrance the travel had (Tristram's way back is the
red portal fallback, its way in the quest's Cairn Stones; the Canyon is reached by waypoint or the portal home);
"Forgetting the X waypoint." is said after the record is saved (the same lines); the fallbacks follow the route leg in
the chain and run only when it found no route, as before, since the route leg takes every hop it has a route for.
Tests: `TravelerTests` (the legs' precedence; each hop's legs in order until one takes her on; no hop where she
stands; no leg is "No route"; 40 hops at most; the hop's state and town; a journey inside a journey; the travel flag
on while travelling and back after, nested and on a failure; the portal home from more than a level away with 3
scrolls, not on a retreat, falling through when it does not open; the portal back; a seam no walk crosses noted and
gone round, on that map only; no route left to the fallbacks; the red portal; the portal home to the waypoints; the one
new game never from town; the waypoint passed never ending the hop; the waypoint that leaves the fewest levels, none
that saves fewer than two, a failed one or one leading to a stuck warp skipped, the distance rule out of town, none on
a retreat; a waypoint used recorded; one that did not take her forgotten, closed and not tried again; no waypoint a
failure; a waypoint passed activated once; the registry: a town's, memory's and the record's, remembered once and kept,
forgotten only when on record, per difficulty), green. Built and unit-tested only, as this run asked.
Deferred live check: a `--trail` run that travels every act's waypoints (a new waypoint activated on the way:
"Activating the X waypoint.", one taken: "Taking the waypoint to X (N levels from Y, instead of M on foot).") and
across acts ("X -> LutGholein by waypoint (on to Y, in Act2)."), to town by portal from far ("X -> RogueEncampment by
town portal.") and back through it, Tristram by the Cairn Stones and out by the red portal ("No way from Tristram to
... on foot: taking the red portal."), the Canyon of the Magi (by waypoint, or "No way from X to CanyonOfTheMagi on
foot: to town by town portal first."), the Arcane Sanctuary's portal from the Palace Cellar, the River of Flame and the
Worldstone Keep; a stuck step home by portal ("... To town by town portal, and on by waypoint.") going round another
way and not back through that portal; the walk past low monsters while travelling as before (the travel flag); the
panel naming the waypoint and the way as a player would; screenshots of each act's waypoint, Tristram, the Canyon and
the Keep; the Idle and Slow lines equal to the baseline (no new stretch in UseWaypoint, TravelTo or WaitForArea).

## Stage 33: Interaction and loot

`ObjectInteractor` (UseObject), `NpcInteractor` (TalkTo, OpenDialog, CloseDialog),
`Cinematics`, `LootCollector` + `DefaultPickupPolicy` (IsWanted, now pure: its selling-trip side effect becomes a
`NeedTown` raised by `TownTripCheck` at the same moment), `ShrineUser` and quest item recovery.

*Working:* the golden `IsWanted` tests are equal. *Verify:* live: talk to every Act 1 NPC, a selling trip
triggered by loot, a quest item picked up.

*Done.* In `D2Dotnet.Automation.Interaction`: `ObjectInteractor` holds Bot.UseObject and PresetPosition;
`NpcInteractor` TalkTo, OpenDialog and CloseDialog (the NPC's town the facts' `TownNpcs.NpcTown`, which was
Bot.NpcTowns; the journey there the `Traveler`'s); `Cinematics` Bot.WaitThroughCinematic, TravelEastQuest's Space
presses after Tyrael's portal (`SkipArrival`) and TheEnd's Esc (`SkipEnd`); `LootCollector` PickUpNearby,
RecoverQuestItems (the quest item recovery), IgnoreItem (`Ignore`, with `Ignored`) and QuestItems, with the items left
for good and the tries at each (were `_unreachableItems`, `_pickTries`) and `PickupReach`; `ShrineUser`
UseNearbyObjects with the objects used (`_usedObjects`), `ObjectReach` and `ShrineReach`. All moved verbatim with their
comments and lines; the times are the clock's `TimeProvider` (the system's in the bot, so the same). `IsWanted` is
`DefaultPickupPolicy`, an `IPickupPolicy` (`Decide(Item, PickupContext) -> PickupDecision`: `Take`, `Leave`, or
`NeedsRoom` for a valuable find with no room), pure: the selling trip it started is `Town.TownTripCheck.NoRoomFor`,
which `LootCollector.IsWanted` asks at that same moment when the policy says NeedsRoom (with `_nextSellingTrip`; the
trip itself, Bot.SellingTrip, moved there too, and throws the `NeedTownException` as before when she cannot go and come
back). `TownTripCheck` also holds the repairs trip of an exploring walk (`RepairTripIfDue`, with `_nextRepairTrip`) and
the trip for something broken (Bot.GoRepairWhenBroken as `RepairWhenBroken`, with `_nextBrokenCheck` and
`_brokenSentToTown`). In `Items`: `InventoryRoom` holds the room the policy asks (TownChores.FreeCellsOf, HasReserve,
FitsKeepingReserve, Fits and the reserve's 2 by 4; Shop.LootRoom and FitsColumn; the SampleBot's forward). What they
still borrow from the bot is the new seam `ILegacyInteraction` (what an item is worth and whether it is worn, the
loose scrolls, the belt's layout, the no-potion rule, MakeRoomFor, IsImmune, the selling visit, RepairsAffordable and
Proof), implemented in `Bot.Interaction.cs`, which builds them; the bot's members forward. Departures, and why: the
doors, warps, waypoints and town portals (stages 27 to 32) still reach the object click through their seams'
`UseObject`, the waypoints the dialog's close through `ILegacyNavigation.CloseDialog`, the walk the pick-up and the
shrines through `ILegacyWalk`, and the NPC menu (L2) the dialog through `ILegacyNpcDialog`: each is a cycle (the walk
opens doors and the object click walks; the NPCs travel and the travel closes dialogs; the walk picks up and the
pick-up walks; a panel may not call up into L3), which the bot's lazy members break by forwarding at the call, so
those seam members now forward to the library and stay until the composition root builds the parts (a `Lazy` or a
factory there); `ShrineUser.Helps` is the shrine table as a static, asked per shrine with the same read of her (it was
a local function over one read); `PickupContext` holds her, what she carries and her mercenary, and the policy asks
the no-potion rule and the belt's layout of the seam, as the code read them at that point; the golden `IsWanted` and
`MakeRoomFor` tests set the `TownTripCheck`'s `_nextSellingTrip` and read the `LootCollector`'s `Ignored` (the answers
unchanged). Tests: `InteractionTests` (the room and the belt's columns; the policy: gold while worth it, what is worth
it asked with her gold carried and stashed and the gear of both, a loose scroll left, the block kept free and taken
only by a valuable or a big item, a small one in any cell once the block is gone, NeedsRoom for a valuable find with
no room, gold farming's plain gear, a potion into the belt or up to the reserve, one beyond its kind's columns left;
the town trips: to sell and back once in five minutes, none on a retreat or without a scroll, a town errand when the
portal fails either way, gold farming's every time, none from town, repairs with the gold once in ten minutes,
something broken once per item and not from town; the pick-up: quest items first then the nearest, nothing with a
monster close she can hurt, three tries then left for good and a quest item never, gold's plain low click, an
ignored item never, a full find sold on the way, quest items lying about recovered; the objects: clicked through
memory and waited for, none in sight a failure, the one asked for of two, the preset; the NPCs: the dialog opened by
the click and closed with Escape, one that never opens a failure with a screenshot each try, a quest speech enough
when asked, Escape three times at most; the cinematics: Space every three seconds until there, none over the loading
screen, a timeout, the seven Spaces of an arrival; the shrines that help, an experience shrine first and each object
used once, chests only when quiet and locked ones with a key, nothing on a retreat), green; the golden `IsWanted` and
`MakeRoomFor` tests equal. Built and unit-tested only, as this run asked.
Deferred live check: a `--trail` run that talks to every Act 1 NPC (Akara, Kashya, Charsi, Gheed, Warriv, Cain:
"X: attempt 0, at ...", no "Could not open X's dialog."), an NPC of another act's town ("X lives in Y: going there
first."), a quest speech let run (Akara after the Den, "the click began their speech"); a selling trip started by
loot ("No room for the Rare X: to town to sell, and back by the portal." then "Back in X after selling: picking up
on.", the item picked up after), a quest item picked up (the Scroll of Inifuss or the Horadric Malus, "Picked up
X."), one dropped for room and recovered ("The X lies at ...: picking it up."); chests opened and their drop picked
up, a shrine used ("Using a X Shrine."), none on a retreat; the repairs trip ("Equipment is nearly broken ...") and a
broken item's trip once; an act's closing cinematic skipped (Warriv east, Tyrael's portal) and the end's Esc; the
panel's step ("... (picking up X)", "opening X's dialog, attempt N") as a player would read it; screenshots of an NPC
dialog, the selling trip in town and the find picked up after it, a chest's drop, a shrine; the Idle and Slow lines
equal to the baseline (no new stretch in OpenDialog, UseObject, PickUpNearby or WaitThroughCinematic).

## Stage 34: Combat I

`MonsterQueries`, `ThreatTracker` (4301-4356), `HazardService` (ground fire, lightning, rays),
`AreaClearer` (FightNearby) + `SummonersFirstSelector`, `RangedPositioning` (WayToClearShot, CastRange,
MissileHalfWidth) and `MonsterMotionTracker`.

*Working:* forwarders. *Verify:* live: a clear of the Cold Plains; a fire-enchanted pack.

*Done.* In `World`: `MonsterQueries` holds Bot.Monsters.cs's Enemies, LowExperienceGap, DrainsMana, AttackUsesMana,
GivesExperience, ShocksWhenHit, IsImmune, IsDeadly, DeadlyBelowLevel, Resistance, SummonerReach, IsSummoner and
InTheWay; `ThreatTracker` Bot.Oncoming (with `OncomingRange` and `_lastSeenAt`) and Bot.MonsterToFight (the grid the
bot last made, `_grid`, as before, not a new one; the missile's half width given by the composition, as L1 may not
use L3's `RangedPositioning`); `TargetBlacklist` the monsters given up on (`_givenUp`, GivenUp) and the kinds left
alone after three unhurt give-ups (`_unhurtGiveUps`, Hopeless), whose writes in Bot.Fight are `GiveUp`,
`NoteUnhurt` and `NoteKilled` (section 8.3 placed it here; this stage moved it, as FightNearby and the threats ask
it). In `Combat`: `HazardService` the fire on the ground (`OwnFire`, now a frozen set with the same names and
comparer, `_fireSeen`, GroundFire, InFire), the rays (`FromRay`), StepOutOfFire and DodgeLightning (with
`_lastLightningDodge`), the way out the movement's Escape as before; `RangedPositioning` WayToClearShot, `CastRange`
and `MissileHalfWidth`; `AreaClearer` FightNearby, its choice of the next monster an `ITargetSelector`,
`SummonersFirstSelector` (summoners, then mana drainers for a spell, then a clear line, then the nearest: the same
order); `MonsterMotionTracker` ClassCombat's `_seen`, Observe and StandsStill (ClassCombat holds one, so
`new ClassCombat()` still stands alone); `TooDangerousException` the SampleBot's TooDangerous (a plain exception as
it was, not an interrupt; the SampleBot's name is a global alias). All moved verbatim with their comments; the
times are the clock's `TimeProvider` (the system's in the bot, so the same). What they still borrow from the bot is
the new seam `ILegacyCombat` (her read, the act's map and the one held, `_act`, the grid and the one held, the
retreat, the travel flag and the walk under way, the class's CanHurt and the fight of one monster, Bot.Fight),
implemented in `Bot.Combat.cs`, which builds them; the bot's members forward. Departures, and why: `ITargetSelector`
takes her and the grid (`Next(MainPlayer, MapGrid, candidates)`) until stage 35's `FightContext` holds them, and
`RangedPositioning` is not yet an `IPositioning` (that takes the `FightContext` too); the earlier seams' combat
members (`ILegacyWalk.Oncoming`, `IsImmune`, `GivenUp`, `Hopeless`, `GivesExperience`, `FightNearby`,
`MonsterToFight`, `OncomingRange`; `ILegacyTownPortal.FightNearby`, `GroundFire`, `InFire`, `MissileHalfWidth`;
`ILegacyInteraction.IsImmune`) stay and forward through the bot to the library, as the stage-33 seams did, until
the composition root builds the parts (taking them out now would rebuild the walk's, the portal's and the pick-up's
fakes for no change in behaviour). Tests: `CombatTests` (the enemies in range nearest first without the freed
barbarians, the dead and the NPCs; a trapped soul immune without asking the attack; lightning enchanted deadly; the
attack's mana; the monster in the way; a minute given up, three unhurt give-ups hopeless in that area and not a
unique's, a kill clearing it; oncoming ahead and close, further once it moved towards her and not when it walks
away, near the path ahead; a monster to fight in range, not an immune one or one behind a wall; enemy fire seen and
her own not (another class's is), each kind logged once; out of the fire to a spot five off; lightning dodged off a
boss's line at most every 0.6 s; the ray and the fire's reach; the clear shot in range with the line free, and past
Normal further from the pack; a monster standing still after 0.4 s; too dangerous below level 13; nothing to fight
leaves the step; and with the game's tables: summoners first and from further, each fought once a round, bosses
30 s and plain ones 12, the mana drainer before a nearer monster for a spell, a clear line before a blocked one, the
given up, hopeless, immune and unworthy left), green; the golden ClassCombat decisions and the walk's tests equal.
Built and unit-tested only, as this run asked.
Deferred live check: a `--trail` run that clears the Cold Plains (FightNearby: "X N: killed after ...", the step
"... (looking for a fight)" back to the walk's after each clear, summoners such as Fallen Shamans fought first, and
no Slow or Idle stretch new against the baseline), a monster coming at her on the way fought first ("N coming at her
along the way ahead: fighting them first."), a fire-enchanted pack whose fire on the ground she steps out of
("Fire on the ground: ...", "Standing in fire at ...: out to ...") and a lightning enchanted one dodged ("Lightning at
her (...): out of its way to ...") or left below level 13 ("... too dangerous below level 13."), a monster given up
on and left for a minute ("gave up on X" screenshot), and the Meteor still cast only at a pack standing still; the
panel's step ("out of the fire", "out of the lightning", "fighting X") as a player would read it; screenshots of the
clear, the fire stepped out of and the kill.

## Stage 35: Combat II: the fight loop, first half

`FightEngine` + `FightContext`/`FightSession`, and the tactics
LightningDodge, FireStep, CurseEvasion, SummonerPriority, BossKite, DiabloBeamDodge and AvoidRetaliation, one per
commit. The rest of the old loop runs as one `LegacyFightTail` tactic.

*Working:* golden tests over recorded fights assert that the same rule fires on the same tick. *Verify:* live:
Blood Raven, a lightning-enchanted unique, a curse.

*Done.* In `Combat`: `FightEngine` is Bot.Fight, moved verbatim with its comments: the opening (the step, the
reason, the picture and line of a notable one), the checks each tick that end the fight (no time left, no attack
4 s in or for 4 s later, the target killed or lost), the survival check and the mercenary's kind at each tick, and
the closing (the give-up left for a minute with its screenshot, three unhurt give-ups, a kill clearing the kind, the
closing line). The loop's locals are a `FightSession` made by the call; a tick's reads are a `FightContext` (her,
the target, the grid made at the first ask: the old loop made it after the immunity check, and no tactic before
asks it). Each rule of the loop's body is an `IFightTactic` asked in `Order`, the first that handles the tick ends
it (the old `continue`), one that ends the fight gives the outcome (`TacticResult.End`, the old `break`):
`LightningDodge` (100), `FireStep` (200), `ImmuneTarget` (300), `CurseEvasion` (400, with the bot's
`_cursedSince`, kept across fights as it was), `SummonerPriority` (500), `BossKite` (600), `DiabloBeamDodge` (700,
reading `VitalsHistory`) and `AvoidRetaliation` (800), one commit each. The rest of the old loop, from the monster
pressing her on, is the SampleBot's `LegacyFightTail` (order 10 000, nested in `Bot`, moved as it was: each
`continue` is `Handled`, each `break` an `End`, the locals the session's); stage 36 splits it. `_modesSeen` is the
session's `ModesSeen`. What the engine and tactics borrow from the bot is the new seam `ILegacyFight` (CanCast,
TeleportTo, MoveTo, Proof, Screenshot, DrinkIfNeeded, CheckMercenaryKind, the skill the class chose last), built in
`Bot.Combat.cs` (`Bot.Fights`); Bot.Fight forwards to the engine. Departures, and why: the tactics are synchronous
(`Try`, not `TryAsync`), like every step round them since stage 28; `AppliesTo(CharacterProfile)` is left out
until the profiles exist (stage 40), as every tactic applies to the one class played; `ImmuneTarget` is a tactic
the plan did not name, because the old loop ended the fight there, between the fire and the curse, and a rule of
the chain keeps it in the same place; `ILegacyCombat.Fight` stays (the bot forwards it to the engine), as the
clear of an area asks it through the seam until the composition root hands the clear its engine. The golden test
was written from the moved tactics, not before the move: the old loop could not run one tick at a time without
acting, so `FightEngineTests` pins each rule against the old conditions (its limits, spots and lines) and
`FightTacticsGoldenTests` (`FightTactics.txt`) pins which rule handles the first tick at the four monsters nearest
her in each recorded fight (as recorded, and cursed by Amplify Damage), with the moves it asks for, for stage 36's
split to keep. `SkillTraitsTests` reads `OwnFire` where stage 34 put it. Green with the Architecture tests; the
golden `Teleport_decisions` test still calls Bot's `NextTeleport`, which stage 28 moved (a failure from before this
stage). Built and unit-tested only, as this run asked.
Deferred live check: a `--trail` run with fights of each moved rule, the log's "X N: killed after ..." lines and the
Idle and Slow lines no worse than the baseline: Blood Raven (a boss within 7 moved away from: "BloodRaven at ...:
walking to ..." or "teleported to ...", the step "fighting BloodRaven N (away from the boss)"; her zombies in the
line handled by the rest of the loop as before; screenshots of the start, mid-fight and the kill), a
lightning-enchanted unique or a scarab pack ("throws lightning when hit: stepping off to ..." or "... cannot get off
it (pinned by others): fighting from here."; a charged bolt dodged), a curse in Act 4 ("Cursed (AmplifyDamage) with N
monsters within 14: teleporting away until it wears off.", "waiting out ...", "The curse has worn off after N s"),
a summoner left for ("left for a summoner" then the shaman fought), fire stepped out of in a fight, and an immune
monster ended at once ("immune to every attack"); the panel's step as a player would read it; nothing that fought
before now gives up sooner (compare the attacks and outcomes per kill with a run before stage 35).

## Stage 36: Combat III: the rest and the attack

PressingAttacker, DoorOnLine, LineOfSight, Approach, Kite, ClearLine,
NoDamageReposition and CasterMeleeGiveUp; `ICombat` becomes `IAttackStrategy` with `ClassCombat` as
`SkillTableAttack` (the Sorceress table unchanged), and `SorceressMeteorTactics` + `IPackOpener`; `Boss.Fight`
becomes `BossFighter` + `PlainBossTactic` and `PortalFirstBossTactic`.

*Working:* golden tests equal. *Verify:* live: Andariel, Duriel (portal first), the Council, plus one forced
exit at low life; screenshots along the way.

*Done.* In `Combat`: the rest of the old loop (stage 35's `LegacyFightTail`) is split into tactics, moved verbatim
with their comments, in the old order: `PressingAttacker` (900), `DoorOnLine` (1000), `LineOfSight` (1100),
`Approach` (1200), `Kite` (1300), `ArmsLengthAttacker` (1350), `ClearLine` (1400), `NoDamageReposition` (1500),
`CasterMeleeGiveUp` (1600) and `AttackTarget` (1700, "the chain ends with IAttackStrategy"); each `continue` is
`Handled`, each `break` an `End` with its outcome, the locals the `FightSession`'s. `ICombat` is `IAttackStrategy`
(without the Bot parameter and without MeteorAt), `ClassCombat` its `SkillTableAttack` (the Sorceress table
unchanged), the Meteor's rules (MeteorFits, at her feet, at the mercenary's pack, at a spot) `SorceressMeteorTactics`,
which is also the walk's `IPackOpener` (`NoPackOpener` the default); `Bot.LastFlinch`/`FlinchedLately` is
`FlinchWatch`, noted by the attack's burst and asked by `Kite`. What the attack still borrows from the bot is the new
seam `ILegacyAttack` (the aim and its height, the hover held for a burst, a skill's mana cost, the skill key that did
not select). `Boss.Fight` is `BossFighter`, asking its `IBossTactic`s highest `Priority` first: `PlainBossTactic`
(the loop as it was) and `PortalFirstBossTactic` (in an act boss's level, `Bot.HitAndRun`: the same loop with the
town portal opened where the boss is first seen; `CanUse` asked when the fight begins, before any move, where the old
loop asked it at the first sight, which is the same moment). The SampleBot builds them all in `Bot.Combat.cs`
(`Bot.Combat`, `Bot.PackOpener`, `Bot.Fights`, `Bot.Bosses`); `ClassCombat` and `Boss.Fight` stay as one-line
forwarders. Departures, and why: synchronous (`Attack`, `Fight`, not the async forms), like every step round them;
`IAttackStrategy.Choose` gives the skill (null for the staff), not an `AttackChoice`, and its members take her as
read, not a `FightContext`, as the clear of an area and the walk ask them outside a fight; `SorceressMeteorTactics`
is a hook of `SkillTableAttack` (`IAttackTactics`: `Allows`, `BeforeAttack`) rather than a decorator round it,
because the Meteor's rule acts inside the choice, before the pack's and the weak target's picks; `ArmsLengthAttacker`
is a tactic the plan did not name (the old loop hit the one at arm's length there, after the step back and before the
line); the closed door `DoorOnLine` finds is the tick's (`FightContext.ClosedDoor`), as a door it cannot try still
blocks the line for `LineOfSight`, as the old loop's local did; `BossContext` holds the boss's test and name, not a
`Monster`, as the loop finds the boss itself (and again after losing it); the boss fight's outcome is the old bool.
Tests: `FightEngineTests.Rest.cs` pins each split rule against the old conditions (the one pressing her hit first,
not an immune one; a door on the line opened, one that did not open blocking the line; a door beside her once moves
got no shot; a wall walked round for a clear shot, no way round ending the fight; closer to casting range, then a
teleport, then given up, never into a crowd or beside a champion; a step back from two at arm's length, not from one
at good health, once a second and a half, and none after one that got her nowhere; past one in the line four times,
then it hit; a hurt target's fight put off, eight casts that did not hurt moving her; the staff not taken among
others past Normal; the attack on the target with its counts), the attack (the table's strongest skill with points,
a resisted one not, the staff at an immune one; the Meteor held back at one on the move, cast at a pack standing still
and where she lands, not at a few points), the flinch, and the boss fight (the highest usable tactic, the portal's in
an act boss's level; a boss fought until dead, an immune one left with `false`). The golden `FightTactics.txt` is
equal (the rest standing in for the split rules); `FightTacticsSplit.txt` pins the same ticks run by the whole chain
as the bot builds it, the attacks (with the skill the bot's attack would choose) and a door's opening kept, written
from the moved tactics as stage 35's was; `ClassCombat.txt` is equal through the bot's `Combat`; `SkillTraitsTests`
reads the tables where they moved. Green with the Architecture tests (the golden `Teleport_decisions` failure is from
before stage 35). Built and unit-tested only, as this run asked.
Deferred live check: a `--trail` run that fights Andariel ("Andariel found." and its picture, the fight's "Andariel
N: killed after ..." with "with <skill>", the boss stepped back from and kited, screenshots of the start, mid-fight
and the kill), Duriel and the High Council with the portal first ("A town portal standing for the fight with
Duriel.", the portal seen standing in a screenshot), one forced exit at low life through that portal and back with
the boss still hurt; in ordinary fights each split rule seen at least once in the log or on the panel (the one at arm's
length hit first, "A closed X ... is between her and Y: opening it.", "fighting X N (to a clear shot)" / "(round the
wall)", "(closer, out of range)" and "Could not get closer to X", "Stepped back from ... this fight.", "X is in the
way of Y: moving N steps for a clear shot.", "N attacks did not hurt X: moving closer.", "no skill of hers hurts it
... not with the staff, left alone." in Nightmare); the Meteor at a pack where a teleport lands, at her own feet and at
the mercenary's pack ("Meteor at her own feet: ...", "Meteor at the mercenary's pack: ..."), and only at a pack
standing still; no new "Slow attack start" lines; the attacks and outcomes per kill no worse than a run before stage
35, and the Idle and Slow lines no worse than the baseline.

## Stage 37: Town I: the pipeline

`TownRoutine` + `ITownTask`, each task wrapping today's TownChores method;
`TownVisitProfile` Full, Quick and Selling in exactly TownChores.Run's order. The 9 TownChores statics become task
state (section 8).

*Working:* `new TownChores(bot).Run()` at its six call sites becomes `TownRoutine.RunAsync`. *Verify:* a golden
test lists the tasks run for recorded town contexts; live: a full visit in each act's town.

*Done.* In `Activities`: `ITownTask` (`Name`, `ShouldRun(TownContext, out reason)`, `Run`), `TownTaskResult`
(`Skipped`, `Done`, `Changed`), `TownContext` (the profile, the state, the steps as they went), `TownStep` (the task,
the reason the panel shows while it runs, the follow-ups `IfChanged`), `TownVisitProfile` `Full`, `Quick` and
`Selling` (with `TownTaskNames`) in exactly TownChores.Run's and SellingVisit's order and reasons, and `TownRoutine`,
which runs a profile's steps in order, each within its reason, the follow-ups of a step whose task changed something
(the old `if (WearSetGroup()) WearUpgrades();`, the purchases' `WearUpgrades(); GearMercenary();`), nothing out of town
(but the selling visit, made wherever she is, as it was), the full visit in place of the quick one with her corpse in
town, and the visit's close whatever happened (the old finally) through the new seam `ILegacyTown` (`InTown`,
`CorpseInTown`, `EndVisit`). The SampleBot's `TownTasks.cs` holds the tasks, each wrapping today's TownChores method
(or the call Run made: the stash's, the cube's, the shop's), the old ifs before a call their `ShouldRun`; the pieces of
Run that were no method (her corpse picked up, what she carries logged, the quick visit's announcement, the broken
item and the short belt, the leftovers identified and sold, the close) are TownChores methods now, moved verbatim.
The 9 statics are task state: `RepairTask.NoRepairUntil` and `FailedWithGold` (was `RepairFailedWithGold`, read by
the retreat), `HireMercenaryTask.NoHireUntil`, `InspectShopsTask.LookedOverIn`, `HuntBasesTask.NextHunt`, and the
routine's `TownVisitState` (`RightMercenaryKind`, `MercenaryBesideSince`, `NextHireEntry`, `MercenaryDead`, read by
the shop and written by the survival check). `_refusedByMercenary`, `_refusedKinds` and `_whyLogged` stay statics
for stage 39 (MercenaryService, the item formatter). The six call sites call `Bot.VisitTown(profile, ui)`
(`TownTasks.Visit`, one TownChores per visit, its `_mercenaryWantsGold` the visit's as it was, with the GameUi the
caller gave, as before); `TownChores.Run` and `SellingVisit` stay as one-line forwarders. Departures, and why:
synchronous (`Run`, not `RunAsync`), like every step round it; no `ITownTask.Order`, because the old visit runs some
tasks more than once (the repair before spending and after it, the upgrades worn after each purchase, the belt, the
keys, the sale), so a profile is the sequence of steps naming their tasks; the state keeps the statics' lifetime (the
process: one bot, one `TownTasks`), the game scope of section 8.3 waiting for stage 40; `TownVisitState` also holds the
mercenary's kind and death, as they are reset together with `_besideSince`. Tests: `TownRoutineTests` (the order and
reasons, a skipped task's reason, the follow-ups within the step's reason, nothing out of town, the selling visit
anywhere, the quick visit made full with her corpse in town, the close after a throw, a missing task refused before
anything runs, the three default profiles step by step); the golden `TownVisits.txt` lists, at each recorded town
moment (as recorded, with her corpse in town, out of town), the steps of the full (nothing changing, everything
changing), quick and selling visits run by the bot's own tasks over the replayed game, their work not done, with the
reason shown while each runs and why a skipped one was skipped. Built and unit-tested only, as this run asked.
Deferred live check: a `--trail` run with a full town visit in each act's town (Rogue Encampment, Lut Gholein, Kurast
Docks, the Pandemonium Fortress, Harrogath): the log's lines in the old order ("Carrying (...)", identify, the
stash's upgrades, "Durability: ..." and "Repaired at X", the mercenary geared, the runes cubed, the treasures stashed,
the sale, the purchases, "Inventory packed", the gold stashed last), the panel's reasons as before ("worn items lose
durability: ...", "loot of no use to her: ..."), a screenshot at the visit's start and end in each town; one quick
visit after a hit-and-run fight ("A quick town visit: the belt refilled, then back to the fight.", a broken item
repaired when there is one) and one selling trip through the portal and back; the mercenary's kind judged in the field
("The mercenary is X (states ...)") and a dead one resurrected; a failed repair not tried again for 30 minutes and no
retreat for repairs with no more gold than at the failure; no visit that leaves a dialog or panel open or an item on
the cursor, and the Idle and Slow lines in town no worse than the baseline.

## Stage 38: Town II: services

`ShopService` + `RestockService` + `ProfileRestockPlan` (Shop.cs 243-607 and the belt
layout), `StashService`, `GoldService`, `RepairService`, `IdentifyService`, `HoradricCube` (QuestsAct3.cs:626,
used by RuneUpgrades, Shop and Program) and `CubeUpgrades` (RuneUpgrades.Run).

*Working:* the tasks call the services. *Verify:* live: restock, repair, identify, a rune upgrade in the cube.

*Done.* In `Town`, moved verbatim with their comments: `ShopService` (Shop.cs's purse, trade, `Buy` with the repair
reserve, `BuyThis`, the goods and the potion shop over the VendorPanel, the bot's or one over a visit's GameUi; the
sellers of potions, scrolls and keys and the smith), `IRestockPlan` with `ProfileRestockPlan` (PotionsWanted,
ManaMissing, Antidotes, Thawings, BeltLayout, Surplus, the rejuvenations carried and wanted, the numbers 6/14/4/6/3;
the caster predicate is `UsesMana` until the profile's at stage 42), `RestockService` (BuyPotions with its tabs and
the Trade row's fallback, BuyScrolls, BuyKeysAtKeyVendor, BuyKeys, CubeRejuvenations), `StashService` (StashPanel.cs's
TakeUpgrades, Take, StoreTreasures, StoreStacked, Open, FreePlace, SwapOutWorse; the statics `_summarized` and
`ToSell` its state), `GoldService` (StashGold with `CarryFloat`, WithdrawGold, WithdrawForPotions), `RepairService`
(TownChores.Repair with its button; `NoRepairUntil` and `FailedWithGold`, stage 37's RepairTask state, now its own,
the task forwarding to it), `IdentifyService` (Identify, the Cains, `CainIn`), `HoradricCube` (QuestsAct3.cs's
Transmute and EmptyCube) and `CubeUpgrades` (RuneUpgrades: Run, Next, StashFreeCells, Reserve, FullBelow). The
SampleBot builds them in `Bot.TownServices.cs` (`Bot.Shops`, `RestockPlan`, `Restock`, `Stash`, `Gold`, `Repairs`,
`Identifier`, `Cube`, `CubeUpgrades`); the town tasks call them with the visit's GameUi; Shop, StashPanel,
RuneUpgrades, HoradricCube and TownChores' StashGold, WithdrawGold, WithdrawForPotions, Repair, Identify and CainIn
stay as one-line forwarders (the static field `StashPanel.ToSell` could not forward: its one reader, the sale, reads
`Bot.Stash.ToSell`). What they still borrow is the new seam `ILegacyTownServices` (the player and town, gold
farming's NoPotions, what she carries, the dialog's and panels' close and the chores' close that stows the cursor's
item, the cursor, the object click, the room made and the pickups, the durability, whether the mercenary is dead,
the sale of loot to the smith, Failure and Proof); what the stash asks of the item rules is the seam `ILegacyItems`
(stage 39's GearEvaluator and IStashPolicy). Departures, and why: synchronous (`Run`-style void members, not async),
like the steps round them; `IRestockPlan` asks the old questions, not `Lines(TownContext)`, because the old purchase
interleaves its buys with the gold and room left after each (a `RestockLine` form is a behaviour change of its own),
and `TownContext` is L4, above the L3 services; the services that clicked through a visit's own GameUi take it as a
parameter (`BuyPotions(ui)`, `Repair(ui)`, `Identify(ui)`, the gold's), as the old per-visit TownChores held it; the
old repair gate and StashGold's two checks are named (`RepairService.Wanted`, `GoldService.Movement`,
`NeededForPurchases`) so the tests can pin them, the same conditions; the waits are the game clock's (the bot's
Clock, as before) and the times its TimeProvider (the system's in the bot); the log lines go through [LoggerMessage]
in the same words. Tests: `TownServicesTests` (the belt's layout for each class and with Andariel or Duriel ahead,
the antidotes and thawings, the spares the loot room leaves, the mana missing and not while gold farming or poor, the
surplus column, a rejuvenation to make, the old numbers through Shop's forwarders, the gold moved at the stash and
the gold a purchase needs, the repair gate, the next rune upgrade with the reserve and the skipped, the stash's free
cells and free place, what is identified, Cain's towns, the sellers, the seams on the bot); the golden
`DecisionGoldenTests` (Shop.BeltLayout, now the plan's), `PureFactsGoldenTests` (RuneUpgrades.Next, now
CubeUpgrades'), `ItemGridGoldenTests` (StashPanel.FreePlace, now the StashService's) and `TownNpcsTests` (the Cains,
read in IdentifyService) are equal. Green with the Architecture tests. Built and unit-tested only, as this run asked.
Deferred live check: a `--trail` run with full town visits in at least two acts' towns: the restock ("Bought N ...",
the belt filled healing first and mana last, "Keys: a -> b" at Hratli in Act 3, the tomes' scrolls at Drognan in Act
2, antidotes with Andariel ahead and thawings once Duriel is next), a repair ("Durability: ..." then "Repaired at
<smith> (lowest durability was N%)", gold taken out of the stash first when short, the loot sold to the smith and the
repair tried again when the gold ran short; a failed repair not retried for 30 minutes), identifying at Deckard Cain
("Identified N items at Deckard Cain: ...") and with the tome in Act 1 before he is freed, the stash ("Stashed the
<quality> <item>: of no use now, never sold.", runes and gems on their tabs, "Took the ... from the stash: of use
now"), the gold ("Stashed N gold (stash: M)" over 12,000 carried, "Took N gold out of the stash" below it), a
rejuvenation made in the cube ("The Horadric Cube: ... into a RejuvenationPotion.") and, with the stash full, a rune
upgrade ("The stash is full (N cells free): runes and gems combined in the cube." and "Combined runes and gems in the
cube N times"); screenshots of the shop, the smith's repair, the stash and the cube at work; no dialog, panel or item
on the cursor left after a visit, and the Idle and Slow lines in town no worse than the baseline.

## Stage 39: Items and mercenary

`GearEvaluator` (GearValue + ItemRules scoring), `GearStrengthGoal`, the keep, sell and
stash policies, `MercenaryService` (KindFor, hire, gear, refused sets), and `RunewordPlanner` + `RunewordCrafter`
+ `BaseHunter`. Then one `behaviour:` commit: the refused unit-id sets live in the game scope (cleared each game).

*Working:* the golden item tests are equal. *Verify:* live: a runeword made, the mercenary hired and geared, a
Countess run; the "why kept" log lines compared with the baseline.
**Done.** `Items.GearEvaluator` (implementing `IItemEvaluator`) is ItemRules' instance rules moved verbatim (SlotOf,
CanWear, IsForClass, NeedsOf, Score, Gain, ValueOf, SetBonus, GainOf, SetGroup, IsWorthPickingUp, the mercenary's
slot, wear, score and upgrade, IsUpgrade, Replaces; `IsBase` named, the old private check); its Strength check and
`StrengthWanted` are `GearStrengthGoal`'s (`Consider`, asked first by IsUpgrade as before; CharacterBuild.StrengthFor
reads it through `Bot.Items.StrengthWanted`); the static keep rules (IsBroken, IsSupply, TomeOf, IsLooseScroll,
IsKept, IsTreasure, IsRune) are `KeepPolicy`'s; IsToSell, IsCharm, IsGoodCharm and SellingBelowGold `SellPolicy`'s;
the SampleBot's `Slot` enum is `GearSlot` (aliased as Slot in the SampleBot). The stash's questions (the seam
`ILegacyItems`, gone) are `IStashPolicy`, answered by `GearStashPolicy` over the gear rules. Runewords.cs is
`RunewordPlanner` (its Plan `RunewordPlan`, its CountessPlan `CountessRunewordPlan`, the same ToString; the socket
file an injected `ISocketCountStore`, so Sockets and RememberSockets are instance members) and `RunewordCrafter`
(MakeAll, Make; a base the rune did not go into is the planner's `Refuse`). TownChores' InspectShops and HuntBases are
`BaseHunter`'s, with the tasks' `LookedOverIn` and `NextHunt`; its mercenary is `Town.MercenaryService` (KindFor,
IsKind, CheckMercenaryKind, the hire with the resurrection and Greiz's list, HireWithSaleGold, GearMercenary, the
refused sets and the HireMercenary task's `NoHireUntil`). TownVisitState's mercenary members are the L3
`Town.MercenaryState`'s (TownVisitState is one, so the routine and the service share the object). What the mercenary
and the base hunt still borrow is the new seam `ILegacyMercenary` (TravelTo, HasBeenInAct, the difficulty and the
game's seed, gold farming asked for, the chores' stow of the cursor's item). The SampleBot builds them (`Bot.Items`,
`Selling`, `StashPolicy`, `Runewords`, `RunewordCrafter`, `BaseHunter`, `Mercenaries`); ItemRules' statics,
TownChores' members and the tasks' state are one-line forwarders until stage 69. The `behaviour:` commit: the items
refused by unit id (the mercenary's, the runeword bases') and the carried gear whose reason for not being sold was
logged (`_whyLogged`, now `SellPolicy.ExplainOnce`) are forgotten after entering each new game (the three are
`IGameLifecycleHandler`s, order 0, with the portal); the kinds the mercenary refused at his level are by kind, not
unit id, and stay. Departures, and why: the old questions are kept (`Score(item, class)`, `IsUpgrade(item, player,
equipped)`, `BestFor(base)`), not the sketch's `EquipTarget`, `KeepContext`, `RunewordContext` and `TownContext`
forms: every caller asks them so today, TownContext is L4 above these L3 services, and the contexts wait for the
profile (stage 40); `KeepPolicy` is static (pure predicates, no context; a replaceable keep policy, the NIP file,
comes with its first other implementation); the sale itself (spare potions, scrolls, clutter, the shop's clicks)
stays TownChores.Sell, only its gear rule moved; synchronous members like the steps round them; the visit's
`_mercenaryWantsGold` stays the visit's (TownChores), HireMercenary and HireWithSaleGold returning it; the waits are
the game's clock with their old names, the times its TimeProvider (the system's in the bot), the log lines
[LoggerMessage] in the same words. Tests: `ItemsTests` (the keep policy, the slots hers and the mercenary's, wearing
by Strength, the build's weights, the Strength wanted within 40 and not beyond, the sale's rule and charms, the gear
explained once a game, the stash's policy, fingerprints, planned bases and remembered sockets, Leaf planned with Tir
and Ral and a refused base left alone only until the next game, the mercenary's kind and the resurrection's price,
the shops' budget and vendors, the seams); the golden `DecisionGoldenTests` ItemRules and Runewords decisions are
equal (bot.Selling.IsToSell where bot.Items.IsToSell was). Built and unit-tested only, as this run asked.
Deferred live check: a `--trail` run of town visits over at least one new game and a Countess run: the "why kept"
lines ("Carried, not sold: ...", once per item per game, again after a new game) compared with the baseline; a
runeword made ("Runeword: making ...", "... is in the ...", "Runeword: X is made." and its
proof screenshot), the runes taken from the stash for it; "Strength wanted: N for a ..." when a clear upgrade needs
Strength, and the stat points going there; the mercenary resurrected or hired ("Resurrected the mercenary at ...",
"Hired a mercenary at Greiz ...") and judged in the field ("The mercenary is Act2Defensive (states ...)"), geared
("The mercenary wears ... instead of ...", screenshot), an item he refuses not offered again that game but weighed
again after a new one; the look over the shops once a game ("Looking over the shops with N gold to spend",
"From X's shop: ...") and the base hunt every 30 minutes ("Runeword bases wanted (weighed in N ms): ...", the towns
visited, back home); the Countess run choosing its runeword target as before; the stash still storing treasures and
taking upgrades out (it asks the IStashPolicy now); no new Idle or Slow lines in town against the baseline.
