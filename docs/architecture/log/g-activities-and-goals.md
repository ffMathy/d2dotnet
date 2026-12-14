# Phase G: activities and goals

(Each stage as it was planned, then what was done. Where one says *scoped*, section 7.3 has what came of it.)


## Stage 51: GoalRunner

`IActivity` with an adapter over the old `IQuest`; `GoalRunner` with the `IInterruptHandler`
chain cut from QuestRunner.Run's catch ladder in order; `PriorityActivitySelector` reproducing Next/NextAlive;
reason strings to the reporter; `NoSwallowedInterruptsTests` switched to enforcing.

*Working:* `QuestRunner.Run` forwards to `GoalRunner`. *Verify:* a golden test over recorded quest-state
sequences gives the same order; live: a NeedTown retry, a LowLife retreat, a Stuck new game.
Done: `Activities.IActivity` (Title, a `LogName` for the log's lines that named a quest by its id, IsDone, `Readiness`
Ready/NotYet/Blocked with a reason, MinimumLevel, RewardGivers, Run) and `ActivityContext` (the reporter, for now);
`Goals.IGoal`, `IActivitySelector` and `ActivityChoice` (the activity and its reason), `PriorityActivitySelector`
(QuestRunner.Next moved verbatim: the first not done and ready, asked twice over as before, the reason "the next quest
not done: <title>"), `IRequiredLevelPolicy` (RequiredLevel, Record with `TryOutcome.DrivenOut`), `IInterruptHandler`
with `InterruptResolution` (Resume, Reselect, NewGame, Stop, and a death met while handling) and `InterruptContext`
(the activity, the context, the run's `GoalRunState`: the stucks in a row), and `GoalRunner`: QuestRunner.Run's loop and
NextAlive moved verbatim (the try count and its 300 cap, the try line, the chores' re-pick, the level wanted and the
levelling within its reason, the run within the choice's reason through `IActivityReporter.Because`, the 30 deaths,
the death loop's own catches). The catch ladder is cut into handlers in its order (`GoalRunner.DefaultHandlers`):
`DangerInterruptHandler` (LowLife or TooDangerous: counted, out of the game), `NeedTownInterruptHandler` (to town and
the same quest again; "Life" or "Mana" counted; stuck on the way logged; hurt on the way out of the game),
`DiedInterruptHandler` (counted, then the runner's death loop), `StuckInterruptHandler` (the walk's blocks cleared, a
new game on the third in a row), `StoppedInterruptHandler` (the stop goes on); an error that is no interrupt goes to
`UnexpectedErrorHandler` (its stack and a screenshot, out of the game, the fifth in ten minutes goes on), through the
runner's `catch (Exception) when (e is not AutomationInterruptedException)`, which takes what the old
`when (e is not BotStopped)` took. `TooDangerousException` is now an `AutomationInterruptedException` (section 7.2's
family; QuestRunner.Run caught it beside LowLife); no catch changes with it. The seam `Migration.ILegacyGoalRunner`
(ReadLevel, Level, Trying, Prepare, LevelUp, Starting, Completed, ExitAndRetry, Retreat, Respawn, ClearWalkBlocks,
Screenshot) is implemented by the SampleBot's `QuestRunner`, with the loop body round each try moved there verbatim
(calibration, the hurt check, the start out of town, the first quest log and timings, the healer, points, skills,
rewards, books and the town visit), and so is `IRequiredLevelPolicy` (the guide's boss level, the beatings and the hard
tries, CountBossBeating) until stage 52. `LegacyQuestActivity` adapts each old `IQuest` (one adapter a quest, always
ready) and `LegacyQuestGoal` lists them; `QuestRunner.Run` forwards to `GoalRunner.Run` a difficulty at a time and
keeps the difficulty's end (the rewards, Tyrael's portal, the next difficulty); `QuestRunner.Next` forwards to the
selector. `NoSwallowedInterruptsTests` enforces: no catch of every exception lets an interrupt be taken (the 16 found
carry `when (e is not AutomationInterruptedException)` now: each read the game's memory or ran on a thread of its own
where no interrupt is thrown, so nothing changes; the overlay's, the probes', the hang probe's, the input hook's install,
and `Bot.Describe`'s `when (e is not BotStopped)`), the library's interrupt names are read beside the SampleBot's
aliases, and only the goal layer (`D2Dotnet.Automation.Goals`) catches an interrupt by name. Departures, and why:
synchronous (`Run`, `Handle`), like every step round them; Run returns nothing (the runner asks IsDone after it, as
before, so a check that throws does so where it did); the selector does not put levelling or gold farming first yet
(the runner asks for the level after the town chores, as QuestRunner.Run did, and gold farming is the first quest of
the list: stage 52's `EscalatingLevelPolicy`, `LevellingActivity` and `IFundsRequests`); every resolution but Stop goes
back to the selector, which picks the same quest while it is the first not done (the old loop's way); the death loop
stays the runner's (the handlers hand it the death). The 14 catches of an interrupt by name outside the goal layer that
stage 51 found (the levelling's TooDangerous, the walk's and the cube's Stuck recoveries in the library, Program.cs's
stop and exit codes, the Cairn Stones', the red portal's, a probe's) are listed in the test, which fails on a new one
and on a listed one gone, so the list only shrinks as their code moves (stages 52 to 69); moving them now would change
what they do. Tests: `GoalRunnerTests` (the selector: the first not done with its reason, twice over, the not ready and
blocked passed over; the run in order within each reason; an errand to town and the same activity again, a flight for
life counted, hurt on the way out of the game; low life and too dangerous out of the game; a death counted and come
back from, on the way out too, the 30 deaths; stuck three times in a row a new game, a try through starts the count
again; a stop goes on; the unexpected error out of the game and the fifth in ten minutes goes on, ten minutes apart
never; 300 tries; the chores' re-pick without their round again; the levelling first within its reason; dead when the
next is looked for brought back first; TooDangerous an interrupt), `DecisionGoldenTests.GoalRunner_picks_in_QuestRunner_order`
(the selector over the quests as activities picks what the old Next picked at each recorded town moment and over the
quest-state sequence, the Countess runs due and waiting; `QuestRunner_next`'s golden file unchanged through the
forwarder), `NoSwallowedInterruptsTests` enforcing. Built and unit-tested only, as this run asked.
Deferred live check: a `--trail` run that shows the same lines as before stage 51, word for word: "<quest>: try N at
level L.", "Started out of town ...", the first quest log, timings, stats, skills and missing waypoints once, the reasons
on the panel ("the next quest not done: <quest>", "level L is below the W wanted for <quest>: levelling first"); a
NeedTown retry (an errand: "Retreat"/town portal lines, then the same quest's "try 2" and the quest going on, the
screenshots in town and back); a LowLife or TooDangerous exit ("... Leaving the game to try again.", a new game, the
same quest again, and for an act boss "beaten by the boss N times"); a Stuck new game ("... Stuck three times in a
row. Leaving the game to try again.") or at least "... Trying <QuestId> again."; a death brought back ("Died in ...",
"Pressing Esc", the corpse picked up) and the quest again; End stops the run with its exit code as before; no new Idle
or Slow lines, and no "Unexpected error" lines that were not there before.

## Stage 52: Levelling, funds, farming

`EscalatingLevelPolicy`, `GuideLevellingPlan` (LevellingGuide.cs),
`LevellingAreaSelector` + `AreaDifficultyMemory`, `IFundsRequests` replacing the double `IsDone`, `GoldFarmRun`
and `BossRun` (Countess).

*Working:* the selector order test of stage 51 still passes. *Verify:* live: a levelling stretch chosen with its
reason on the panel; a gold-farm trigger.
Done: `Activities.GuideLevellingPlan` (`ILevellingPlan`: LevellingGuide.cs moved verbatim, its boss levels and places;
`LevellingGuide` forwards), `AreaDifficultyMemory` (QuestRunner's `_tooHardToLevel` over `IAreaDifficultyStore`, the
same too-hard-to-level.txt, and `_drivenOutOnce`: the first flight at a level noted, the second makes the area too hard,
kept), `LevellingAreaSelector` (`ILevellingAreaSelector.Choose` and `EasierThan`: GuideAreas, BestLevellingAreas,
PalaceOpen and EasierElsewhere moved verbatim; `QuestRunner.GuideAreas` forwards for Program.cs), `LevellingActivity`
(LevelUp and LevelUpUntil moved verbatim with the areas explored this game; `ILevellingProgress` gives the policy its
`Levelling` flag and `LevellingIn`), `Goals.EscalatingLevelPolicy` (QuestRunner's RequiredLevel, HardTryLevel,
CountHardTry and CountBossBeating moved verbatim with their state: the guide's boss level raised every second beating,
a level more every third hard try, the 60 s debounce, the 2% boss-progress rule, gold farming's flights not counted,
the levelling's flights to the area memory; time from a `TimeProvider`), `Activities.IQuestActivity` (the quest an
activity belongs to, which the policy keys its counts by as it did by `IQuest.Id`, and `WaitsForGuideLevel`: false for
the boat and the Hell Gate, as before), `Farming.IFundsRequests` with `FundsRequests` and `FundsRequest` (GoldFarmQuest's
`_requested`, `_target` and `_farming`; `Request` logs "Gold farming first: ..." as before) and `IFundsActivity`,
`Farming.GoldFarmRun` (GoldFarmQuest moved verbatim; `GoldFarmOptions` holds its 1,000, 5,000 and level 11 and the spots),
`Farming.BossRun` with `BossRunPreset`, `BossRuns.CountessForRunewordRunes`, `BossRunOptions` (3 in a row, 20 minutes,
a gain of 30, level 12) and `BossRunState` (CountessRunesQuest moved verbatim). `PriorityActivitySelector` takes the
funds requests: one ask, then the gold farming first if a request opened on the way and it is due, which is what the
second ask found (it is the first of the list); without them it asks twice over as before. The SampleBot's
`GoldFarmQuest` and `CountessRunesQuest` stay in `QuestRunner.Quests` as forwarders (their place, id and title are the
list's: the golden `QuestRunner_next` is unchanged), `GoldFarmQuest.Funds` is the run's one blackboard (the statics
were), `LegacyQuestActivity` is an `IQuestActivity` and the gold farming's a `LegacyFundsActivity` (`IFundsActivity`),
built by `QuestRunner.Activities`. Seams: `Migration.ILegacyLevelling` (the act, the town, her and the monsters, her
waypoints, the acts reached, the quest list's checks as GuideAreas asked them, the avoided areas, the travel, Tristram
through the stones, the exploration, the retreat, the portal forgotten, a new game, the points), implemented by
`QuestRunner`; `Migration.ILegacyFarming` (the difficulty, the town, her, her gold, the monsters, the acts reached, the
items owned, the Countess target, the travel, the exploration, the pick-up, the boss fight, the full town visit, a new
game, and `FarmingMode`: no potions, chests within 30 and pick-ups within 25, as GoldFarmQuest set and put back),
implemented by `Bot` (Bot.Farming.cs). Departures, and why: `IFundsRequests` lives in `Farming` (L4), not `Goals`, since
`GoldFarmRun` reads and writes it and a layer uses only those below it; the farming flag is the blackboard's beside the
request (Request's guard reads it, as it read `_farming`), not GoldFarmRun's, which is made anew round the bot each time
(as BossRun is round its `BossRunState`): the quests are one static list made before any bot; the policy's counts are
its own for the run, not yet in a `CharacterMemory` store (they were QuestRunner's fields, kept for the run); the goal
runner still levels through `ILegacyGoalRunner.LevelUp` after the town chores (Prepare), now `LevellingActivity.LevelUp`,
since putting the levelling first in the selector would run it before the chores, a behaviour change for its own commit
once the town routine moves; the `TooDangerous` catch of the levelling moved with it into the library (listed in
`NoSwallowedInterruptsTests` under LevellingActivity.cs). Tests: `LevellingFundsFarmingTests` (the guide; the area
memory; the level wanted: the guide's level for an act boss and not for the boat, the beatings every second a level
more, one fight one beating within a minute, the 2% progress, the hard tries every third a level more and on the way to
the boss, gold farming's flights not counted, the levelling's to the memory, nothing in town; the levelling: the best
fresh area and points, a new game when all are explored, too dangerous out by portal and on, easier areas elsewhere,
Tristram through the stones and avoided areas last; Act 1 Normal's areas; the easier waypoint areas over the game's
data; the funds requests; a request made by a later check puts gold farming first with the funds as the second ask
did; the gold farming's start, end and a purchase's price, its round over the Pit; the Countess three in a row then
twenty minutes and her target every five minutes), `DecisionGoldenTests.GoalRunner_picks_in_QuestRunner_order` (the
selector with the funds over the activities as QuestRunner builds them still picks what the old Next picked; the
Countess runs reset through their `BossRunState`), `QuestRunner_next` unchanged. Built and unit-tested only, as this
run asked.
Deferred live check: a `--trail` run where she levels before a boss: "level L is below the W wanted for <quest>:
levelling first" on the panel, "Level L: levelling to W in <areas>." in the log, the areas explored (screenshots in
them), points spent, a new game when they are all explored, and the boss quest tried once the level is reached; a flight
while levelling ("Driven out (in X) while levelling in Y, the first time at level L.", then "...: an easier area until
level L+1." and the next area); an act boss's beatings ("<quest>: beaten by the boss N times; levelling to L first.");
a gold-farm trigger (below 1,000 gold, or the mercenary's resurrection: "Gold farming first: a mercenary (to 12,000).",
"Gold: G: farming gold until T.", "Gold farming in <spot> ...", no potions bought, the town visit, a new game, then
"Gold: G: done farming." and the quest list going on); Countess runs when a runeword wants her runes ("Countess runes
for ... run 1 of 3", her fight, three new games, "3 runs done; on with the game"); too-hard-to-level.txt still read and
written; no new Idle or Slow lines.

## Stage 53: Quest shapes

`QuestActivity` (template method), `QuestSteps` (Travel, Locate, ClearAround, Interact,
PickUp, FetchFrom, VisitAllPresets, Transmute, KillBoss, TakeObjectPortal, DeliverTo) and `WieldScope`.

*Working:* only tests use them yet. *Verify:* unit tests against `FakeGameState`.
Done: `Quests.QuestActivity` (an `IQuestActivity`; `Run` is the template: the quest's `QuestItems` kept, then its
`RunQuest(QuestContext)`; the old `IQuest`'s defaults: level 1, ready, no reward givers, waits for the guide's level,
done once the quest log says the goal is met as ClearAreaQuest asked it; `Title` from `QuestTitles`, the quest log's
names, `LogName` the id as the log's lines had it), `QuestServices` (the seam, the clock, the equipment, the logger) and
`QuestContext` (the quest, the goal runner's context, `Steps`, `Bot`, `Status`, `Log`); `Quests.QuestSteps`, a chain
run in order by `Run`: `Travel`, `TravelToTown`, `Locate` (the first of the classes the level places), `ClearAround`
(an object) and `ClearAroundLocated`, `Interact` (an object) and `InteractWithLocated`, `PickUp`, `FetchFrom`
(FetchQuestItem, KhalimPartQuest and Act3.FetchFrom merged, with `FetchOptions`: the classes the level may place it
as, the reach, the fight round it, and `FightWhatItCalls`, the Gidbinn altar's minute of fighting what it calls),
`VisitAllPresets` (Terror's End's seals: nearest first, each fought round and clicked until open, then the quest's own
step at each; `VisitOptions`), `Transmute` (to town, the cube, the output checked; also from a `CubeRecipe`),
`KillBoss` (ClearAreaQuest's boss: to where the level places it, the level explored until it is in sight, the fight;
`required` fails when it lives), `TakeObjectPortal` (Act2.ToCanyon's portals, the waypoint on arrival), `DeliverTo` (to
the NPC's own town and a talk), `Wield`/`PutBackWeapon`, `Do`, `Say`, `Proof`, and `FailingWith` (a failure is a
`NavigationStuckException`, the old `Stuck`, unless the quest stops otherwise, as Act 1's `BotStopped` did);
`Items.EquipmentService` with `WieldScope` (`Wield` wears a quest weapon and returns the scope, whose `Dispose` wears
the replaced weapon again once; `PutBack` for a town chore after an interrupt) over `Persistence.IWieldStore`
(`WieldFileStore`: old-weapon-<character>.txt with the unit id, so a restart mid-quest still puts it back;
`InMemoryWieldStore`). Seams: `Migration.ILegacyQuestSteps` (her, the items, objects, monsters and quest log read, the
travel, the presets, the walk and the traveller's go-to, the exploration, the fights, the object clicks, the pick-up and
the quest items kept, the talk, the wait for an area, the waypoint here, the cube, the trail's screenshot) and
`Migration.ILegacyEquipment` (her name, Act3.WearInHand, which now returns the weapon taken off, and
Act3.WearOldWeapon, which now takes the weapon to wear, the static as before when none is given), implemented by `Bot`
(Bot.Quests.cs). Departures, and why: synchronous (`RunQuest`, `QuestSteps.Run`), as `IActivity` is since stage 51; the
overloads with a located object are named `ClearAroundLocated` and `InteractWithLocated` (the public API analyzer
forbids two overloads with optional parameters); one wording for the lines the three fetch copies each worded their own
way ("<quest>: got the <item>."), and the "At the <shown> (the map places a <placed>)." line only when
the two differ; `QuestSteps` puts a wielded weapon back only when its steps went through (no `finally`: an interrupt
leaves the quest weapon worn and the old weapon's id on disk for `PutBack`, as the Compelling Orb quest left it for the
town chore, and no catch by name outside the goal layer is added); `EquipmentService` lives in `Items` beside the
equipment's future clicks, which still are the SampleBot's. Tests: `QuestShapesTests` (22, over a `FakeGameState` the
fake bot reads and answers each step in: the chain deferred and in order; FetchFrom after ClearAround and alone, the
class the level places and the one the game shows, its failures and `FailingWith`, the altar's called fought until
the item is carried, three quiet rounds, the minute; Interact and its failure; the seals nearest first, opened, the
step at each, none placed; Transmute and its check; KillBoss placed, explored, required; the object portal, already
there, not taken; DeliverTo the NPC's own town; Wield put back at the end, kept on an interrupt, the restart's weapon
from disk; the file store; QuestActivity's template and defaults; every quest named). Built and unit-tested only, as
this run asked.
Deferred live check: none of its own (only tests use the shapes until stage 54); with stage 54's quests on it: a
`--trail` run where a FetchFrom quest (Tools of the Trade's Malus) walks up, fights round, clicks once and picks the
item up ("<quest>: got the <item>." in the log, the "at the" and "got the" screenshots), and, from stage 56,
Khalim's Will worn at the Compelling Orb and the old weapon worn again after it (old-weapon-<character>.txt written
then deleted); no new Idle or Slow lines.

## Stage 54: Act 1

Den of Evil, Sisters' Burial Grounds, Search for Cain, Forgotten Tower, Tools of the Trade, Sisters to
the Slaughter, Travel East, Respec, Rewards and Waypoints into `Quests.Act1`, on L3 verbs.

*Working:* the catalogue mixes moved and adapted quests. *Verify:* a live Act 1 with a quest-done screenshot for
each.
Done: `Quests.ClearAreaQuest` (the SampleBot's ClearAreaQuest moved verbatim: to the area, the boss or the named super
unique where the level places it, the level explored until it is in sight, the fight, back to the giver for the quest
log) and Act 1's classes of its shape, `Quests.Act1.DenOfEvil`, `SistersBurialGrounds`, `ForgottenTower` and
`SistersToTheSlaughter` (the list's arguments); `Quests.Act1.SearchForCain` (moved verbatim: the stones first without
scroll or key, the tree, a new game when it gives nothing, Akara, the stones in rounds, the portal, Cain's cage; the
stones' file through `IQuestProgressStore`; `EnterTristram` for the levelling); `Quests.Act1.ToolsOfTheTrade` on the
quest shapes (`Travel`, `FetchFrom` the Malus, `DeliverTo` Charsi, its stop a stop through `FailingWith`);
`Quests.TravelEast` (TravelEastQuest moved verbatim, for every act's way on: the guide's menu, Tyrael's portal, the
cinematics); `Activities.RespecActivity` (RespecQuest moved verbatim, `Wanted` with it; Enter is `VirtualKeys.Return`),
`Activities.RewardsActivity` (RewardsQuest moved verbatim: which rewards wait, the act's town, the talk, which anvil;
`Imbuable`; the items judged by the `IItemEvaluator`, the library's GearEvaluator) and
`Activities.CollectWaypointsActivity` (WaypointsQuest moved verbatim); `Quests.Act1.Act1Quests.All`, the act's own part of
the list in its order. Seam: `Migration.ILegacyActQuests` (the game's data, the difficulty, the profile, the menus, the
level's NPC presets in the world, a walk without a fight, an object clicked by its unit, a new game, the acts she has
been in, the cinematics, the NPC menu's options, a key, the dialog's close, the failure's screenshot, the quest log's
picture, the waypoints and their activation, and the anvil's clicks), implemented by `Bot` (Bot.Quests.cs, each member
the call the old quests made, to the L3 services the bot holds: `Session.NewGame`, `Cinematics`, `Shops.ChooseOption`,
the `WaypointRegistry` and `WaypointTraveler`), with `Bot.QuestServices` (the bot, the clock, an `EquipmentService` over
the `WieldFileStore`, the logger). The SampleBot's `ClearAreaQuest`, `SearchForCainQuest`, `ToolsOfTheTradeQuest`,
`TravelEastQuest`, `RespecQuest`, `RewardsQuest` and `WaypointsQuest` stay in `QuestRunner.Quests` as forwarders that make
the library's quest anew round the bot (as the stage 52 forwarders do), keeping what the quests kept between runs (the
rewards and waypoints given up, as sets the activities take): the catalogue mixes moved quests and adapted ones (Acts 2
to 5), and the golden `QuestRunner_next` and the selector's order are unchanged. Departures, and why: on the L3 verbs
through a seam, not the services themselves, since those are built round the bot until the GameAgent of stage 59 (the
seam names the verbs; the bot forwards to the services); Respec, Rewards and Waypoints are in `Activities` (section 3's
`RespecActivity`, `RewardsActivity`, `CollectWaypointsActivity`), not `Quests.Act1`, since the rewards and waypoints are
every act's and the respec an errand, not a quest; `ClearAreaQuest` and `TravelEast` are in `Quests`, shapes every act
uses (the later acts reach them through the forwarders until their stages); the anvil's clicks (the worn item taken off,
the panel's drop and button) stay the SampleBot's behind `ILegacyActQuests.Anvil` until the equipment's clicks move;
Tools of the Trade's fetch is `FetchFrom`'s (a fight within 15 after the click and the pick-up within 15, the bot's
default reach, as every fetch; its lines "<quest>: the HoradricMalus from the Malus in Barracks." and "<quest>: got the
HoradricMalus."; the "at the Malus" screenshot as before) and Charsi `DeliverTo`'s (her own town, the Rogue
Encampment, where `bot.Town` was the act she stood in); the Cairn Stones' catch of a stop moved with the quest into the
library (listed in `NoSwallowedInterruptsTests` under Quests/Act1/SearchForCain.cs). Tests: `Act1QuestsTests` (25, over
the quest shapes' fake, now `QuestFakes.cs`, with the act quests' seam: the Den explored and Akara, met on the way
without a talk; Blood Raven where placed, fought, Kashya; a quest log that does not move on; the Countess where the map
places her, a super unique no preset places, an unknown name; the Search for Cain with the scroll, without scroll or
key (the stones, the tree, a new game, Akara, the stones), the tree failing twice, the stones opened before, in
Tristram; Tools of the Trade fetched and delivered, carried, never dropped; Travel East by the menu, by Tyrael's portal,
stuck, done once in the next act; the respec reset with Enter and marked, failed, not wanted; the rewards talked for and
the imbue on the anvil, a failure not tried again, `Imbuable`; the waypoints in order, one failing; `Act1Quests.All`'s
order), `DecisionGoldenTests.QuestRunner_next` and `GoalRunner_picks_in_QuestRunner_order` unchanged. Built and
unit-tested only, as this run asked.
Deferred live check: a `--trail` run of Act 1 on a fresh character with a quest-done screenshot for each: "Act1DenOfEvil:
to DenOfEvil.", the den explored, "back to Akara", "Proof Act1DenOfEvil goal met"; Blood Raven ("BloodRaven is placed
at ...: going there.", her fight, Kashya); the Search for Cain (the tree's scroll, Akara, the Cairn Stones' rounds, the
portal, "Entering the portal to Tristram.", Cain's cage; cairn-stones-<character>.txt written); the Countess ("TheCountess
is placed at ..."); Tools of the Trade through FetchFrom ("Act1ToolsOfTheTrade: the HoradricMalus from the Malus in
Barracks.", the "at the Malus" and "got the HoradricMalus" screenshots, Charsi); Andariel and Akara; the respec when the
build asks for it (respec-used.txt, the points spent again); the rewards (Kashya's, Charsi's imbue on the anvil, the quest
log pictured); the act's waypoints; Warriv east through the cinematic to Lut Gholein; the panel naming each quest as
before; no new Idle or Slow lines.

## Stage 55: Act 2

Radament, the Horadric Staff (FetchFrom), Tainted Sun, Arcane Sanctuary, the Summoner, the Seven
Tombs (PlaceStaff, EnterLair). *Verify:* a live Act 2.
Done: `Quests.FetchQuest` (the SampleBot's FetchQuestItem on the quest shapes: `Travel`, then `FetchFrom`, which does its
steps in its order with its reaches; each fetch says when it is done) and Act 2's `Quests.Act2.FetchHoradricCube` (the
Halls of the Dead 3's chest, until carried), `FetchStaffOfKings` (the Maggot Lair 3's chest) and `TaintedSun` (the Claw
Viper Temple 2's altar; both until carried or the staff made or used), with `StaffProgress` (Act2.HasStaff,
StaffPlaced, StaffDone verbatim); `Quests.Act2.RadamentsLair` (the ClearAreaQuest shape with the list's arguments);
`Quests.Act2.HoradricStaff` (`QuestSteps.Transmute` with `CubeRecipes.HoradricStaff`, see below); `Quests.Act2.TheSummoner`
and `ArcaneSanctuary.ToCanyon` (SummonerQuest and Act2.ToCanyon moved verbatim; the sanctuary's portal is
`QuestSteps.TakeObjectPortal`, as stage 53 lifted it from here; the journal, the Summoner's fight and the journal's red
portal as they were); `Quests.Act2.SevenTombs` (SevenTombsQuest moved verbatim with `PlaceStaff`, `EnterLair` and
`TrueTomb`); `Quests.Act2.Act2Quests.All`, the act's part of the list in its order (Radament, the cube, the shaft, the
amulet, the staff, the Summoner, the tombs, the rewards, the waypoints, Meshif east). Seam: `Migration.ILegacyActQuests`
gains the act she is in (`CurrentAct`, the old bot.Act.Act), the levels of its map (`LevelPlaces`, the old
bot.Act.Find(tomb)'s object presets), a fight with one monster by its unit (`Fight`: the Summoner, Duriel), her town
portal opened here and taken back (`OpenPortalHere`, `ReturnThroughPortal`), the inventory opened, the panels closed,
the cursor cleared, and the orifice's `ImbuePanel` (`ImbuePanelOpen`, `ImbuePickUp`, `ImbueDrop`, `ImbueAccept`: the
panel the bot holds, its clicks those of stage 22), implemented by `Bot` (Bot.Quests.cs). The SampleBot's
`FetchQuestItem` (now by the item it fetches), `TransmuteStaffQuest`, `SummonerQuest`, `SevenTombsQuest` and `Act2`
(HasStaff, StaffPlaced, StaffDone, TrueTomb for Program.cs) stay as forwarders that make the library's quest anew round
the bot, so the golden `QuestRunner_next` (each entry's type, id, title and level) and the selector's order are
unchanged; Radament's `ClearAreaQuest` forwarder makes `RadamentsLair`. Departures, and why: the plan's "Horadric Staff
(FetchFrom)" is the three fetches on `FetchFrom`; the staff's transmute is a `behaviour:` commit of its own: the old
quest put the shaft and the amulet into the cube by hand at fixed cells and took the staff out of the first column,
and it now goes through the cube service of stage 38 (`Town.HoradricCube`, as Khalim's Will and the rejuvenations do:
the same trip to town and the same room made for the staff, and besides what was left in the cube taken out first,
the inputs packed by size, the staff taken from where the game put it), its lines and screenshot the `Transmute`
step's ("Act2TheHoradricStaff: StaffOfKings, AmuletOfTheViper into the cube.", "The cube made a HoradricStaff (at x,y
in it).", "HoradricStaff is made.", the "HoradricStaff" screenshot) instead of "The Horadric Staff: the shaft and the
amulet into the cube." and "The Horadric Staff is made."; a fetch's first line is written on arrival in the level, not
before the travel, as Tools of the Trade's since stage 54, and its failures are FetchFrom's ("<area> has no
<container>.", "No <item> after the <container>."); the sanctuary portal's failure reads "Could not take the
ArcaneSanctuaryPortal to ArcaneSanctuary." (TakeObjectPortal's); the journal's red portal is not `TakeObjectPortal`
(it is opened by the journal and waited for, never placed); the two library fetches of the staff's quest are titled
for the panel by what they fetch ("The Horadric Cube", "The Staff of Kings"; the forwarders keep the list's titles);
the orifice's panel goes through the seam's members rather than the `ImbuePanel` itself, as the panel reads its
widget from the game and a quest test could not open it; `ArcaneSanctuary`, `StaffProgress` and `TrueTomb` are public
statics, since the SampleBot's forwarders (and Program.cs's tomb) call them. Tests: `Act2QuestsTests` (18, over the act
quests' fake, now in `QuestFakes.cs` with the wearable evaluator, out of `Act1QuestsTests`, with what Act 2 borrows:
Radament where placed and Atma; the Horadric Cube fetched; a fetch with no container or nothing dropped; the staff's
pieces wanted until carried, the staff made or placed; the staff transmuted in town and a transmute that makes none;
the Summoner by the journal, its red portal and the canyon's waypoint, already in the sanctuary, no journal, a portal
that does not take her; the true tomb; the Seven Tombs with the staff placed, the way down, Duriel, Tyrael and Jerhyn;
through the sanctuary first without the canyon's waypoint, the Summoner left; the staff placed before; back through
her portal to Duriel; from another act and no tomb; the orifice's panel shut, the lair's portal never shown; when the
Seven Tombs are done; `Act2Quests.All`'s order), `Act1QuestsTests`, `DecisionGoldenTests.QuestRunner_next` and
`GoalRunner_picks_in_QuestRunner_order` unchanged, `LayeringTests` and `NoSwallowedInterruptsTests` green. Built and
unit-tested only, as this run asked.
Deferred live check: a `--trail` run of Act 2 with a quest-done screenshot for each: Radament ("Radament is placed at
...: going there.", his fight, Atma, the Book of Skill read); the three fetches through FetchFrom
("Act2TheHoradricStaff: the HoradricCube from the HoradricCubeChest in HallsOfTheDeadLevel3.", the same for the
StaffOfKings in MaggotLairLevel3 and the AmuletOfTheViper in ClawViperTempleLevel2, the "at the" and "got the"
screenshots); the Horadric Staff through the cube service (the behaviour change: "StaffOfKings, AmuletOfTheViper into
the cube.", "The cube made a HoradricStaff", the staff in the inventory, the "HoradricStaff" screenshot, nothing left
in the cube); the Summoner (the sanctuary's portal from the palace cellars, its waypoint, "To Horazon's Journal at
...", "The Summoner found.", the journal's red portal, the canyon's waypoint, "in the Canyon of the Magi"); the Seven
Tombs ("the true tomb is TalRashasTombN", the staff dropped on the orifice and its button, "The Horadric Staff is in
the orifice.", the way down, her portal opened by Duriel, "Duriel found", "Duriel dead", Tyrael, Jerhyn, the quest log
after Duriel), a flight from Duriel and back through her portal if one happens; the act's rewards and waypoints;
Meshif east to the Kurast Docks; the panel naming each quest as before; no new Idle or Slow lines.

## Stage 56: Act 3

Golden Bird, Blackened Temple, Khalim's Will (FetchFrom merges KhalimPartQuest and Act3.FetchFrom),
Lam Esen, Gidbinn, Mephisto with `MephistoMoatTactic` and `CouncilTactic` beside it, Hell Gate.

*Verify:* a live Act 3, the moat trick in the screenshots.

*Done:* `Quests.Act3`, moved verbatim onto `QuestActivity` (the bot's calls the seams', `Bot.Log` the quest's logger,
`Stuck` a `NavigationStuckException`, `BotStopped` an `AutomationStoppedException`, the waits the services' clock with
their old names): `KhalimPartQuest` is the `FetchQuest` shape as `KhalimsPart` (`FetchKhalimsEye`, `FetchKhalimsBrain`,
`FetchKhalimsHeart`; `FetchQuest` now takes `FetchOptions`, the three Khalim chests the classes the level may place);
`KhalimsFlail`, `TransmuteKhalimsWill`, `CompellingOrb` (the will worn by `QuestSteps.Wield` and put back by
`PutBackWeapon`, the `EquipmentService` of stage 53 that calls the SampleBot's `Act3.WearInHand`/`WearOldWeapon`, the
old weapon kept on disk too; a throw leaves the will worn for the town's `WearOldWeapon` chore, as before);
`BlackenedTemple`; `Act3.FightCouncil` as `CouncilTactic.FightUntil`; `MephistoQuest` as `TheGuardian` with the moat
trick as `MephistoMoatTactic` (`CanUse`: a blink that crosses the water and that she has, stage 41 and 50's rule;
`FightAtTheMoat` returns `MoatOutcome.NotLured` or `Fought`, the quest then falling back to the plain fight, the
`ClearAreaQuest` shape with the old arguments); `HellGate`; `LamEsensTome`, `BladeOfTheOldReligion` and `GoldenBird`
(`Act3.FetchFrom` is `QuestSteps.FetchFrom` within 6 with `FightWhatItCalls`); `Act3.WillMade`/`OrbSmashed` as
`KhalimsWillProgress`; `Act3Quests.All` (given the movement and mobilities for the moat). Seam `ILegacyActQuests`
gains `TopUpMana` and `RightClickInInventory` (the Potion of Life), implemented by `Bot`. The SampleBot's Act 3 quests
stay as forwarders (types, ids, titles and reward givers unchanged, so `QuestRunner_next` and the selector's order
are); `Act3` keeps `GoalMet`, `WillMade`/`OrbSmashed` (forwarders) and the weapon swaps of `ILegacyEquipment`;
`FightCouncil`, `FetchFrom` and `WearWill` went with their callers. Departures, and why: neither tactic is registered
in the `BossFighter`'s chain: the quests hold them and ask them, as the old code called them, because the chain is
asked by `KillBoss` after the walk up to the boss (fought on the way, Mephisto is not lured; nothing fights the
council through that walk) and the Guardian's plain fallback would ask the moat again; each still implements
`IBossTactic` (priority 20; the council's `CanUse` in Travincal and its `Fight` until the boss the context tells is
down; the moat's `Fight` true when lured and dead). The Khalim parts' lines are `FetchFrom`'s ("Act3KhalimsWill: the
KhalimsEye from the KhalimChest2 in SpiderCavern." on arrival, "Act3KhalimsWill: got the KhalimsEye."), a level with
no chest failing with "SpiderCavern has no KhalimChest1."; the altars' fetches add an "at the <container>" screenshot,
write "At the <shown> (the map places a <placed>)." only when the two differ, and "<quest>: got the <item>." for
"Got <item>."; the library classes' panel titles name what they fetch or do ("Khalim's Eye", "Khalim's Flail",
"Khalim's Will", "The Compelling Orb"; the forwarders keep the list's). Khalim's Will's transmute stays verbatim (its
own lines, no failure when no will comes out) rather than `QuestSteps.Transmute` as the Horadric Staff's became at
stage 55: the same cube service either way, and no behaviour change was needed. Tests: `Act3QuestsTests` (27, over
the act quests' fake, which gains `TopUpMana`, the right click and `StandAt`); `LayeringTests` and
`NoSwallowedInterruptsTests` green. Built and unit-tested only, as this run asked.
Deferred live check: a `--trail` run of Act 3 with a quest-done screenshot for each: the three Khalim parts through
FetchFrom ("Act3KhalimsWill: the KhalimsEye from the KhalimChestN in SpiderCavern.", the "at the" and "got the"
screenshots, the same for the brain in FlayerDungeonLevel3 and the heart in SewersLevel2Act3); the Gidbinn (Ormus first
when not started, the altar or its decoy, the Flayers it calls fought, "got the TheGidbinn", Ormus and Asheara, the
quest log); Lam Esen's Tome (the temple named, the tome fetched, Alkor, the quest log); the Golden Bird (the hunt,
Meshif, Alkor, "Drank the Potion of Life." with her life up); the flail from the council ("The High Council near: a
town portal left standing for the fight.", the portal in a screenshot, "got Khalim's Flail"); the Blackened Temple
(Cain when the log has not moved on); Khalim's Will transmuted; the Compelling Orb with the will in hand ("Wearing
KhalimsWill", the orb clicked, "The Compelling Orb is smashed.", "Wearing her <weapon> again"); Mephisto by the moat
trick (the mana topped up short of him, the round of teleports, "A town portal standing at the moat.", "Mephisto lured
to the moat", the "Mephisto at the moat" and "Mephisto killed" screenshots, Cain), and once with a character without
Teleport the plain fight; the Hell Gate to the Pandemonium Fortress; the act's rewards and waypoints; the panel naming
each quest as before; no new Idle or Slow lines.

## Stage 57: Act 4

Fallen Angel, Hell Forge, Terror's End with `DiabloSealsTactic`. *Verify:* a live Act 4.

*Done:* `Quests.Act4`, moved verbatim onto `QuestActivity` (the bot's calls the seams', `Boss.Fight` the
`ILegacyQuestSteps.FightBoss`, the walk with its fight on the way the seam's `WalkTo`, `Bot.Log` the quest's logger, `Stuck` a
`NavigationStuckException`, `Clock.Sleep` and `DateTime.UtcNow` the services' clock with their old names):
`TheFallenAngel` (Izual, the `ClearAreaQuest` shape with the list's arguments, as Act 1's and Radament's);
`HellsForge` (HellForgeQuest verbatim: the soulstone from Cain when not carried, the Hellforge in the River of Flame,
Hephasto in up to four rounds, the stone set, the hammer worn by `QuestSteps.Wield` for up to four strikes and put back
by `PutBackWeapon`, the `EquipmentService` of stage 53 calling the SampleBot's `Act3.WearInHand`/`WearOldWeapon`, the
old weapon kept on disk too; as before the hammer is put back after the strikes whatever they did, and the check that
throws comes after); `TerrorsEnd` holding `DiabloSealsTactic` (an `IBossTactic`, priority 20, `CanUse` in the Chaos
Sanctuary, `Fight` the seals opened nearest first through `QuestSteps.VisitAllPresets` (stage 53's lift of this very
loop; its chain named "Terror's End" so the lines read as before), at each the second's pause and `FightSealBosses`
verbatim, then Diablo waited for at the star with the mana topped up, the seal bosses hunted round the seals up to
twice, and fought; true when killed); `Act4Quests.All` (the Fallen Angel, Hell's Forge, Terror's End, the act's
rewards and waypoints, Tyrael's way to Harrogath). No seam member was needed. The SampleBot's `HellForgeQuest` and
`TerrorsEndQuest` stay as forwarders, and its `ClearAreaQuest` forwarder makes `TheFallenAngel` for Izual (types,
ids, titles and reward givers unchanged, so `QuestRunner_next` and the selector's order are). Departures, and why:
the tactic is held and asked by its quest, not registered in the `BossFighter`'s chain, as the Act 3 tactics of
stage 56 (the chain is asked by `KillBoss` after the walk to the boss, and Diablo is placed nowhere until the seals
are open); the Chaos Sanctuary with no seal is checked before the visit so it still fails with "The Chaos Sanctuary
places no seals." (VisitAllPresets words it its own way); the tactic's kill line and picture are named by the
context ("Diablo killed.", as before for Diablo). Tests: `Act4QuestsTests` (12, over the act quests' fake, nothing
added to it: Izual where placed and Tyrael; Hell's Forge with the soulstone from Cain, the hammer from Hephasto and
the strike with it in hand, her weapon worn again; the soulstone carried; Cain giving none and no forge; no hammer
after four rounds; a forge not taking the strike, the weapon worn again before the throw; the seals nearest first
with their bosses and Diablo at the star; De Seis hunted round the seals and Diablo waited for again; Diablo not
coming after two hunts; no seals; the tactic's `CanUse`, priority and boss; `Act4Quests.All`'s order);
`Act3QuestsTests`, `LayeringTests` and `NoSwallowedInterruptsTests` green. Built and unit-tested only, as this run
asked. (`DecisionGoldenTests.Teleport_decisions` fails before and after this stage: it calls the bot's
`NextTeleport` by reflection, which an earlier stage moved; not this stage's.)
Deferred live check: a `--trail` run of Act 4 with a quest-done screenshot for each: Izual ("Act4TheFallenAngel: to
PlainsOfDespair for Izual.", "Izual is placed at ...: going there.", his fight, Tyrael, the two skill points); Hell's
Forge ("Hell's Forge: Mephisto's Soulstone from Cain." when not carried, Cain, "Hell's Forge: to the Hellforge in the
River of Flame.", Hephasto fought, the "got the Hellforge Hammer" screenshot, the stone set, "Wearing HellforgeHammer",
the strike, "Wearing her <weapon> again instead of HellforgeHammer", the "the soulstone smashed" screenshot with the
gems picked up, old-weapon-<character>.txt written then deleted, Cain's reward); Terror's End ("Terror's End: to
DiabloSealN." nearest first, "DiabloSealN is open.", "Seal boss ... fighting it." for the Grand Vizier, Lord De Seis
and the Infector, the "the seals open" screenshot, the mana topped up, Diablo at the star, the "Diablo killed"
screenshot, "Terror's End: the goal is met."; a De Seis hunt if one happens); the act's rewards and waypoints;
Tyrael's way to Harrogath; the panel naming each quest as before; no new Idle or Slow lines.

## Stage 58: Act 5 and the end

Siege on Harrogath, Rescue on Mount Arreat, Prison of Ice, Betrayal of Harrogath, Rite of
Passage with `AncientsTactic`, Eve of Destruction with `BaalWavesTactic`, and `NextDifficulty` (TheEnd.Enter).

*Verify:* a live Act 5 and the entry into Nightmare.

*Done:* `Quests.Act5`, moved verbatim onto `QuestActivity` (the bot's calls the seams', `Boss.Fight` the
`ILegacyQuestSteps.FightBoss`, the walk with its fight on the way the seam's `WalkTo`, `bot.TravelTo(town, fight: true)`
its `TravelTo`, `Bot.Log` the quest's logger, `Stuck` a `NavigationStuckException`, `BotStopped` the
`AutomationStoppedException`, `Clock.Sleep` and `DateTime.UtcNow` the services' clock with their old names):
`SiegeOnHarrogath` (Shenk, "Siege Boss", the `ClearAreaQuest` shape with the list's arguments, as Izual);
`RescueOnMountArreat` (the cages the highlands place, nearest first, each gone to, its guards fought and opened by
its unit, then Qual-Kehk and the quest log's picture); `PrisonOfIce` (Anya seen, Malah's potion, Anya thawed, the
scroll; done only once the scroll is read, as before); `BetrayalOfHarrogath` (Anya's red portal, Nihlathak, Anya);
`RiteOfPassage` holding `AncientsTactic` (an `IBossTactic`, priority 20, `CanUse` on Arreat Summit, `Fight` the altar
walked to and touched when the Ancients are not awake, the 20 s wake, then the rounds of the nearest Ancient until the
quest log says the goal is met or 20 s pass with none to fight; true when it is); `EveOfDestruction` holding
`BaalWavesTactic` (an `IBossTactic`, priority 20, `CanUse` in the Throne of Destruction or the Worldstone Chamber,
`Fight` the waves fought from beside the throne until his portal is open, every branch of the old loop as it was, the
portal taken, then Baal found and fought; the old static `_wavesBegunAt` the tactic's own state, as section 7's
table has it); `TheEnd` (Enter verbatim); `NextDifficulty` (an `IActivity`: the difficulty's end of
`QuestRunner.Run`, Hell the last, else `TheEnd.Enter` then a game on the next difficulty from the character
selection or by a new game, the stop when none starts, the "<difficulty> begun" picture; `Advance` says whether it
went on; `Readiness` Ready only once every quest it is given is done, section 9's rule; `Title` "On to Nightmare",
as a player says it); `Act5Quests.All` (the Siege, the Rescue, the Prison, the Betrayal, the Rite, the act's rewards
and waypoints, the Eve). The seam `ILegacyActQuests` gained a level's placements of an object (the cages), a fight
that passes some monsters over (Baal on his throne), the enemies about a spot, the nearest open ground, the inputs sent
so far, the game's and the character selection's reads, the end cinematic skipped, and a game started from the
character selection or anew on a difficulty; `Bot` implements them with the calls the old code made. The SampleBot's
Act 5 quests and `TheEnd` stay as forwarders, its `ClearAreaQuest` forwarder makes `SiegeOnHarrogath` for Shenk
(types, ids, titles and reward givers unchanged), and `QuestRunner.Run` ends with `NextDifficulty.Advance` (then runs
itself again, as before) until the `CompleteGame` goal of stage 59 has it among its candidates. Departures, and why:
both tactics are held and asked by their quests, not registered in the `BossFighter`'s chain, as the tactics of
stages 56 and 57 (the Ancients are three, woken by the altar; Baal is placed nowhere the chain's walk could reach until
the waves are beaten); the forwarder of Eve of Destruction (one, in the static quest list) keeps its bot's
`BaalWavesTactic`, so the waves stay begun over a trip to town and back as the static did; the travel into the
throne stays in the quest and the waves in the tactic, the "to Baal's throne" line before the travel as before; the
catch of the stop as the red portal's click is checked moved with `TheEnd` (`NoSwallowedInterruptsTests`' list
entry moved with it). Tests: `Act5QuestsTests` (26, over the act quests' fake, which gains the stage's seam members:
the Siege's shape; the cages nearest first and Qual-Kehk, the cage that met the goal; Anya seen, the potion, the thaw
and the scroll, Anya by Drehya's start, no potion, no Anya; the red portal, Nihlathak and Anya, the halls explored,
no portal; the altar and the Ancients nearest first, awake already, not waking, no altar, the tactic's `CanUse` and
test; the waves beside the throne, the portal and Baal, the chamber straight for Baal, the waves kept begun for the
same tactic and not for a new one, the portal not opening, the tactic's `CanUse`; the end with Tyrael and the red
portal, outside the chamber and with no portal; the next difficulty from the selection and by a new game, nothing
beyond Hell, a game not started, its readiness; `Act5Quests.All`'s order); the quest, activity, goal and
architecture tests green. Built and unit-tested only, as this run asked.
Deferred live check: a `--trail` run of Act 5 with a quest-done screenshot for each: Shenk ("Act5SiegeOnHarrogath: to
BloodyFoothills for Siege Boss.", his fight, Larzuk); the Rescue ("Rescue on Mount Arreat: 15 cages in the Frigid
Highlands.", each cage nearest first, the "cage N opened" screenshots, Qual-Kehk, the quest log's picture); the Prison
of Ice ("Prison of Ice: Anya is placed at ...", Malah's potion, the "Anya thawed" screenshot, the scroll from Malah
and read in town); the Betrayal (Anya's red portal, "Nihlathak killed" screenshot, Anya's personalizing); the Rite
of Passage (the altar, the "the Ancients" and "the Ancients beaten" screenshots); the Eve of Destruction (her place
beside the throne, the waves, "the waves beaten" screenshot, the portal, the "Baal killed" screenshot, "the goal is
met"); then the end: "Normal is done: on to Nightmare.", Tyrael, the "the red portal" screenshot, the end cinematic
skipped, "The end: at the character selection.", the "Nightmare begun" screenshot and the first Nightmare quest
chosen; the panel naming each quest as before; no new Idle or Slow lines.

## Stage 59: GameAgent

The facade and its easy methods (`Travel.ToAsync`, `Npcs.TalkToAsync`, `Acts.CompleteAsync`,
`Runewords.ObtainAsync/ObtainBestAsync`, `agent.RunAsync`), and `Goals.CompleteGame/CompleteAct/ReachLevel/ObtainRuneword`.

*Working:* `CompleteGame` reproduces the catalogue (test). *Verify:* `d2dotnet run act 2` from a script, live.

*Done:* `GameAgent` (the root namespace), grouped by noun: `State` (pure reads: the player, the town, the act, the
difficulty, the items, a quest's status), `Travel.ToAsync` and `WalkToAsync` (someone seen, else where the level places
them), `Npcs.TalkToAsync` (to the NPC's town first, `TownNpcs.NpcTown`), `Combat.ClearAreaAsync` and `KillAsync` (by
monster id, the boss fighter's tactics), `Items.PickUpNearbyAsync`, `Town.VisitAsync` and `PortalHomeAsync`,
`Runewords.Best` (the planner's first wanted plan), `ObtainAsync(name, forMercenary)` and `ObtainBestAsync`,
`Quests.CompleteAsync` (every part the catalogue has of the quest), `Acts.CompleteAsync`, `Session.NewGameAsync`, and
`RunAsync(activity)` / `RunGoalAsync(goal)` through the `GoalRunner` and its interrupt handlers (with the town chores
before each try, as every activity of the runner). `Quests.QuestCatalog` (`Build` makes `Act1Quests.All` to
`Act5Quests.All` one after another; `QuestScope.AllQuests` or `RequiredQuests`, the act bosses and what leads to them
with each act's rewards, waypoints and way east; `ForDifficulty`, `ForAct`, `Find`, and the `NextDifficulty` kept per
scope). `Goals.Goals`: `CompleteGame(upTo, scope, catalog, extras)`, `CompleteDifficulty`, `CompleteAct`,
`ReachLevel(level, levelling)` (`LevellingActivity.Reached`), `ObtainRuneword(obtain, helpers)` and `Only(activity)`;
`PlacedActivity` puts an extra first or right after a catalogue activity. `Activities.ObtainRunewordActivity` (ready
with the runes owned and a carried base, not yet naming the missing runes or base, blocked for a name no runeword has;
made by the crafter in town, `RunewordCrafter.Make` public for it). Seam `ILegacyAgent` (the town visit as `--town`
makes it, the town portal home), implemented by `Bot`. The SampleBot's `QuestRunner.Agent` builds the agent round the
bot (the library's catalogue, made once, run by its own runner), and `D2_RUN="act 2"` (`AgentScript`: `act N`,
`quest`, `travel`, `talk`, `kill`, `town`, `runeword best|<name> [mercenary]`, `game`) runs a command through it,
until `d2dotnet run` of stage 67 takes the commands over. Departures, and why: the methods are async in name and
synchronous underneath until stages 60 to 64 (each runs on the caller's thread and its task is complete when it returns,
a throw the task's as an async method's, the token looked at before the step; no `catch`, so no interrupt is
swallowed); the agent is made round the SampleBot's seams and runner, not resolved from a game scope, until the host
(stage 65); the catalogue and the extras are given to the goals, not read from the `ActivityContext` (still the
reporter's), and the extras are placed where the bot's list had them (the gold farming first, the Countess runs after
Akara's respec), the respec, rewards and waypoints keeping their places in the acts' lists, since the selector takes
the first that is due and putting them first would change what she does next (section 9's sketch put them first);
one catalogue for every difficulty (she does every quest on each); a runeword is asked for by its name in runes.txt
(`"Insight"`), the facts library having no runeword enum; `RunGoalAsync` beside `RunAsync` (the public API analyzer
refuses two overloads with optional parameters); `Npcs.ChooseAsync` and `Town.PortalBackAsync` are left out until the
dialog's and the portal's services move; the SampleBot's own quest loop (`QuestRunner.Run`, its legacy list and
`NextDifficulty.Advance`) is unchanged, since running `CompleteGame` there would drop the per-difficulty resets of
`Run` and its end lines, a behaviour change for its own commit when the host takes the loop over (stage 65). The
runner seam of `QuestRunner` now names an activity by `IQuestActivity.Quest` and `IFundsActivity` instead of casting
to the old quest, the same title, potions rule and picture names for every adapted quest, so the agent's library
activities run through it. Tests: `GoalsTests` (10: `CompleteGame` reproduces `QuestRunner.Quests` id for id with the
errands' kinds and titles, then `NextDifficulty`; the next difficulty only below the last; achieved on the last
difficulty; the required scope; `CompleteAct`; `Find`; the extras' places; `ObtainRuneword`, `ReachLevel`, `Only`) and
`GameAgentTests` (12, over the act quests' fake and a runner with its handlers); the golden `QuestRunner_next` and
`GoalRunner_picks_in_QuestRunner_order` unchanged. Built and unit-tested only, as this run asked.
Deferred live check: `D2_RUN="act 2"` with `--trail` from a character in Act 2 (or `D2_RUN="act 1"` from a fresh one):
"D2_RUN \"act 2\": done." after each Act 2 quest in order (Radament, the cube, the staff, the amulet, the Horadric
Staff, the Summoner, the Seven Tombs, the rewards, the waypoints, Meshif's boat), each quest's start and done
screenshots named by its quest id as in a normal run, the town chores before each, the panel naming each quest as a
player would; an interrupt on the way (a retreat or a death) handled as in a normal run and the act carried on; then
`D2_RUN="talk Akara"` from Lut Gholein (to the Rogue Encampment by waypoint, her dialog opened) and
`D2_RUN="runeword best"` in town (a runeword made or "not done" with the reason in the log); no new Idle or Slow lines.

## Stage 60: Async: World and Steps

Replace `Clock.Sleep` with `await Clock.DelayAsync` and synchronous members with
async ones in these namespaces. Callers above use `SyncBridge.Run`, the only sync-over-async allowed (safe
because the bot thread has no `SynchronizationContext`; documented on the type). The heartbeat at waits (stage 23)
belongs to a thread: an awaited wait takes the calling thread's safe point as it begins, so a wait made after an
`await` resumed on a pool thread does not beat; before the first awaited wait moves off the bot's thread, the safe
point becomes the flow's (an `AsyncLocal` set by `BeatOn`, with the flow suppressed where the bot starts its
probes' threads), pinned by a test that awaits twice and still beats.

*Verify:* the live click list of stage 17.

*Done:* World: `GameClock`'s safe point is the flow's as well as the thread's: `BeatOn` also sets it on the calling
flow (an `AsyncLocal`, given back when the scope ends, and no longer beaten by a flow that kept it after), so an awaited
wait that went on on a pool thread beats the heartbeat of the thread that began the flow and is shown as that thread's
wait (`WaitOn`, which the idle log reads); a dedicated thread that inherited the flow (a probe, the hover writer) never
takes it, only the thread that began it and a pool thread (where an await resumes). `DetachedStart.Run` starts a
thread, timer or pool work with the flow suppressed: the SampleBot's watchdog timer, hang probe, idle log, gap log,
screenshot saving, proof trail timer, overlay and snapshot recorder threads, and the library's hover writer and
click writer start through it. `SyncBridge.Run` (World, documented on the type: no `SynchronizationContext` on the
bot's thread, a caller's set aside for the run; the task's own exception thrown) is the only sync-over-async, and
`GetAwaiter().GetResult()` is banned elsewhere in the automation projects and the SampleBot (BannedSymbols.Waits.txt);
the `AgentScript` goes through it. Steps: `IUnitTargeter.InteractAsync` (the memory targeter's two waits awaited, its
writer awaited at the end; the screen search, which waits on nothing, complete when it returns),
`ISkillCaster.SelectRightAsync` and `PressOrCastAsync`, `ISkillHotkeys.EnsureBoundAsync`, `IWaypointMenu.ChooseAsync`
and `CloseIfOpenAsync`, and the panels' members that wait (`CubePanel`, `GameUi.SpendStatPointAsync`,
`SpendSkillPointAsync`, `ClosePanelsAsync`, `GoldDialog`, `ImbuePanel`, `InventoryPanel.OpenAsync`/`CloseAsync`,
`NpcDialog.ChooseOptionAsync`/`ChooseOptionByKeysAsync`, `StashPanel`, `VendorPanel`, `WaypointPanel`), each wait
`await clock.DelayAsync` with the same duration and name, a token passed down; nothing else changed. Their callers
above (Combat, Movement, Navigation, Survival, Town, Items and the SampleBot) call them through `SyncBridge.Run`, one
call each, until their own stages. Departures, and why: the members that do not wait stay synchronous (the clicks on a
panel, `IUnitTargeter.Hold`, whose hover writer waits on its own thread, the input itself, as section 5.2 has them);
`NpcDialog.Open` and `Close` stay synchronous pass-throughs to the `ILegacyNpcDialog` seam (the bot's walk and click,
which turn asynchronous with Interaction at stage 63); `SkillHotkeys` keeps its `closePanels` callback an `Action`
(the SampleBot's own panels close it); `IGameClock.Sleep` stays for the namespaces above until stage 64. Tests:
`FlowSafePointTests` (4: a wait awaited twice still beats after resuming on a pool thread, the second wait shown as
the bot thread's, pool work and a timer started off the flow never beat, the flow's point ends with its scope) and
`SyncBridgeTests` (3: the result, the task's own exception, a caller's context set aside and given back); the test
fakes of the caster and the waypoint menu answer the async members. The automation tests pass but
`DecisionGoldenTests.Teleport_decisions`, which already failed before this stage (it calls the bot's `NextTeleport`,
moved into the `Walker` at stage 28 or later). Built and unit-tested only, as this run asked.
Deferred live check: a `--trail` run from town through the waypoint (the act's tab and the row clicked), a shop
(Trade picked by the keys, potions bought), the stash (tabs, gold in and out), the cube (a transmute) and a fight with
a skill selected and a town portal cast (the click list of stage 17, the same clicks and waits in the same order as
before the stage); in the log no new Idle or Slow lines (an awaited wait is the same length: compare the waits'
lengths with stage 1's baseline), the heartbeat's gap log silent during the panels' waits (the safe point beats
from the pool thread), the stop key (End) honoured inside a shop's waits, and the idle log naming the panels' waits
("Shop.Buy", "UseWaypoint", "StashPanel.ShowTab") as the bot thread's.

## Stage 61: Async: Movement and Navigation

The same. *Verify:* the travel run of stage 32.

*Done:* Movement: `IMobility.MoveToAsync` and `IMovement.MoveToAsync`/`EscapeAsync`/`MoveAsync` (the questions `Can`,
`Has` and `RequiredSkills` stay synchronous); `DefaultMovement` awaits each mobility in turn; `CastBlinkMobility.CastToAsync`
and `TimedHopAsync` (its cooldown, the animation's rest and the 60 ms polls awaited on the clock, the caster's
`SelectRightAsync` awaited, no longer bridged), `TeleportMobility.TeleportToAsync`/`TimedTeleportAsync`,
`LeapMobility.LeapToAsync`, `WalkMobility.FollowPathAsync` and `MoveToAsync` (the straight run's and the walk's 120 ms
awaited). Navigation: `IAreaTransitionWaiter.WaitWhileInAsync`/`WaitForAreaAsync`/`WaitWhileLoadingAsync`,
`Walker.WalkToAsync` (the interjections, the hops, the steps and the stuck chain awaited; the session given back in its
`finally` as before), `InterjectionRunner.RunAsync` and `IInterjection.RunAsync`, `StuckChain.ResolveAsync` and
`IStuckHandler.TryAsync` (the mercenary's 800 ms awaited), `DoorService.OpenBetweenAsync`, `WarpTraveler.TakeAsync`/
`EnterWarpAsync` and `IWarpObstacleHandler.ClearAsync` (the lever's 1.5 s, the cover's 500 ms), `SeamCrosser.CrossAsync`,
`LevelExplorer.ExploreAsync`, `WaypointTraveler.ActivateWaypointHereAsync`/`ActivateWaypointAsync`/
`TakeWaypointTowardsAsync`/`UseWaypointAsync` (the menu's `ChooseAsync` and `CloseIfOpenAsync` awaited, no longer
bridged), `ITravelLeg.TryTravelAsync`, `TravelState.TravelFirstToAsync` and `Traveler.TravelToAsync` (each leg awaited in
turn, the first that takes her on ending the hop, as `Any` did). Each wait is `await clock.DelayAsync` with the same
duration and name, a token passed down to it; nothing else changed. The seam's walk is `ILegacyMovement.WalkToAsync`,
the bot's a plain forward to the `Walker`'s. Callers above (Combat: `BossFighter`, `HazardService` and the tactics
that move; Interaction: `LootCollector`, `NpcInteractor`, `ObjectInteractor`; `MephistoMoatTactic`; `GameSessionManager`;
`DeathRecovery`; `TownPortalService`) and the SampleBot's forwarders (`Bot.WalkTo`, `FollowPath`, `MoveTo`,
`ExploreLevel`, `TravelTo`, `EnterWarp`, `WaitForArea`, `WaitWhileLoading`, `ActivateWaypointHere`, `ActivateWaypoint`,
`UseWaypoint`, `TeleportTo`, `TimedTeleport`) call them through `SyncBridge.Run`, one call each, until their own stages.
Departures, and why: an async method takes no `ref`, so the trip's time in casts a hop adds to is a `StrongBox<double>`
(`TimedHopAsync`, `TimedTeleportAsync`; the bot's `TimedTeleport` keeps its `ref` over it); `WalkMobility`'s straight run
is `MoveToAsync(Point, CancellationToken)` with no default token (the public API analyzer allows one overload with
optional parameters, and `MoveToAsync(MoveContext, Point, ...)` is the interface's); `DoorService.OpenInWay` and
`OpenBlocking` stay synchronous pass-throughs to the seam's object click (it waits in the bot, and turns asynchronous with
Interaction at stage 63), as do the town portal trips and the new game the travel legs call (stage 63); the
interjections, the door, give-up and portal-over-warp handlers and the legs that wait on nothing of their own implement
the async members by running their verbatim bodies and returning a completed task. A walk inside a walk that goes
through a synchronous caller (the pick-up on the way to a chest: the interjection, the seam, the bot's `LootCollector`,
then `SyncBridge.Run` of the inner walk) blocks the pool thread the outer walk resumed on for the inner walk's length;
safe (no `SynchronizationContext`, the flow's safe point beats the heartbeat), and gone when Combat, Interaction and Town
turn asynchronous (stages 62 and 63). Tests: the moves', walk's and journey's tests await the async members; the test
clock honours a cancelled token as the game clock does; new: a straight run, a step along a path and a teleport each end
at their first wait when their token is cancelled, the moves hand their token to the mobility that moves her, a
cancelled walk ends at its first step's wait and gives its session back, a leg that awaits ends the hop before the next
leg is tried and gets the journey's token (the travel flag cleared after). The automation tests pass (1048) but
`DecisionGoldenTests.Teleport_decisions`, which failed before this stage (stage 60's note). Built and unit-tested only,
as this run asked.
Deferred live check: the travel run of stage 32 under `--trail`: from town through a waypoint (the waypoint menu's tab
and row, `UseWaypoint`'s wait for the area), a walk across a level with Teleport (the hops and the trip's line "Teleported
N times ... a cast X s, between hops Y s" with the same times as before), a seam crossed (`CrossAsync`), a warp taken
(stairs, a cover or lever if met: "Pulling the lever", "Opening the ... over the warp"), a pick-up and a chest on the way
(the walk inside a walk, its session given back), a stall resolved (the mercenary's 800 ms or a side step), an explored
level (the rooms' lines) and the portal home; in the log no new Idle or Slow lines (an awaited wait is the same length:
compare the waits' lengths with stage 1's baseline), the heartbeat's gap log silent during the walk's waits, the idle
log naming "FollowPath", "TeleportTo", "TimedTeleport", "WaitForArea" and "WaitWhileLoading" as the bot thread's
waits, and the stop key (End) honoured mid-walk.

## Stage 62: Async: Combat and Survival

The same. *Verify:* the boss run of stage 36.

*Done:* Combat: `IFightTactic.TryAsync` (a `ValueTask<TacticResult>`, as section 5.3 has it; `SummonerPriority` and
`CasterMeleeGiveUp`, which wait on nothing, answer at once with their verbatim bodies), `FightEngine.TickAsync` and
`FightAsync` (each tactic, the survival check and the mercenary's kind awaited in the same order), `IAttackStrategy.AttackAsync`
(`SkillTableAttack`: the select, the hook before the aim, the swing, the burst's 40 ms clicks, the staff's 250 ms and the
survival check inside a burst awaited), `IAttackTactics.BeforeAttackAsync` (`SorceressMeteorTactics`, `CorpseExplosionFollowUp`,
`FightBuffs`; `AttackTacticsChain` awaits them in turn, the first that casts ending it, as `Any` did), `IPackOpener.OpenOnPackAsync`,
`SkillCast.AtSelfAsync`/`AtSpotAsync`/`AtUnitAsync`/`HoldAsync`, `MeleeSwing.SwingAsync`, `WeaponSwapCast.AtUnitAsync`,
`IBuffStrategy.KeepUpAsync` and `ISummonStrategy.MaintainAsync` (as section 5.3 has them), `HazardService.StepOutOfFireAsync` and
`DodgeLightningAsync`, `IBossTactic.FightAsync` with `BossFighter.FightAsync` (still Boss.Fight's bool) and `AreaClearer.FightNearbyAsync`;
the caster's select, the hotkeys' binding, the moves, the escapes, the door and the walks up to a boss awaited instead of
bridged. Survival: `SurvivalCheck.CheckAsync` (the drinks and the wait for mana awaited; the throws the same, out of the
awaited task), `PotionDrinker.DrinkFromInventoryAsync` and `DrinkAsync` (the panel's opening and closing awaited),
`DeathRecovery.ComeBackAsync`/`RespawnAsync`/`RecoverAtStartAsync` and `CorpseRecovery.PickedUpAsync`. Each wait is
`await clock.DelayAsync` with the same duration and name, a token passed down; nothing else changed. Seams: `ILegacyCombat.FightAsync`,
`ILegacyFight.MoveToAsync` and `DrinkIfNeededAsync` (the bot's: the engine's fight, the walk's straight run, and the
repairs and mercenary before the awaited check), and `ILegacyWalk.FightNearbyAsync` and `MeteorAtAsync` (the bot's: the
clear and the pack opener), so the `Walker`, the `LevelExplorer` and the oncoming threat's and buffs' interjections await
the fights and casts on the way: the walk inside a walk through a synchronous caller that stage 61 noted no longer goes
through a fight. Callers above (`GameSessionManager`'s come-back) and the SampleBot's forwarders (`Bot.Fight`,
`FightNearby`, `DrinkIfNeeded`, `StepOutOfFire`, `DodgeLightning`, `ComeBackFromDeath`, `Respawn`, the corpse's pickup,
`TopUpMana`'s and `InventoryPanel.Drink`'s potion, the boss fights of the quests and farming, `RecoverAtStart` in
Program.cs) call them through `SyncBridge.Run`, one call each, until their own stages. Departures, and why: the act's
boss tactics (`CouncilTactic`, `MephistoMoatTactic`, `DiabloSealsTactic`, `AncientsTactic`, `BaalWavesTactic`) fight
through the bot's synchronous steps until the quests' stage (64): their `FightAsync` runs the verbatim `Fight` and
returns a completed task, and the quests that call `Fight` directly keep it; `Retreat.ToTown` and `CorpsePickupHandler`
stay synchronous, as they wait on nothing of their own (the portal home, the walk home, the healer and the corpse's pickup
are the bot's, turning asynchronous with Town, Interaction and Session at stage 63); the portal opened where a boss is
first seen stays an `Action` (the town portal is stage 63's); the belt's key press (`DrinkFromBelt`) waits on nothing and
stays synchronous; the attack keeps its members' shape of stage 36 (her as read, not a `FightContext`; the skill, not an
`AttackChoice`). Tests: the tactics', the engine's, the attack's, the hooks', the boss fighter's, the clear's, the death's
and the corpse's tests await the async members (`Assert.ThrowsAsync` where a throw is expected); the fakes of
`IFightTactic`, `IAttackStrategy`, `IAttackTactics`, `IBossTactic`, `ILegacyCombat`, `ILegacyFight` and `ILegacyWalk`
answer the async members; new: the tick hands the fight's token to each tactic it asks, a tactic that awaits ends the
tick before the next is asked, a cancelled fight ends at its tactics' first wait with no closing line, the hooks before
the aim are awaited in turn and the first that casts ends them, no pack opener casts nothing, and a cancelled come-back
from death ends at its first wait with the death guard on again. The automation tests pass (1055) but
`DecisionGoldenTests.Teleport_decisions`, which failed before this stage (stage 60's note). Built and unit-tested only,
as this run asked.
Deferred live check: the boss run of stage 36 under `--trail` (Blood Raven or Andariel: the walk up to her, "found",
the fight of 120 s rounds, the portal left standing in an act boss's level, "killed"), with a pack fought on the way
(the walk's `FightNearbyAsync`: the oncoming threat's fight, the pack where a hop lands with the Meteor first when
she has it, "a Meteor at ... then fighting them from here first"), the fight's tactics live (a lightning dodge or a
step out of fire, a kite, a clear shot, the attack's burst: the same casts per second and "Slow attack start" lines
no more often than before), a potion drunk from the belt and one from the inventory (the panel opened and closed),
the buffs and summons cast on arrival and before the boss for a class that has them, and a death (Esc, the new game, the
corpse picked up and "all her gear is back"); in the log no new Idle or Slow lines (an awaited wait is the same length:
compare "ClassCombat.Attack", "Fight", "DrinkIfNeeded", "ComeBackFromDeath" and "CorpseGuard.PickedUp" with stage 1's
baseline), the heartbeat's gap log silent during the fight's waits, the idle log naming those waits as the bot
thread's, and the stop key (End) honoured mid-fight.

## Stage 63: Async: Town, Items, Interaction, Session

The same. *Verify:* a full town visit and a death.

*Done:* Town: `ShopService` (`OpenTradeAsync`, `ChooseOptionAsync`, `ChooseOptionByKeysAsync`, `BuyThisAsync`, `BuyAsync`,
`AllGoodsAsync`, `OpenPotionShopAsync`), `TownWaits.WaitAsync` (each service's own `WaitAsync` with it), `GoldService`
(`StashGoldAsync`, `WithdrawGoldAsync`, `WithdrawForPotionsAsync`), `HoradricCube.TransmuteAsync`/`EmptyCubeAsync`,
`IdentifyService.IdentifyAsync`, `MercenaryService` (`HireMercenaryAsync`, `GearMercenaryAsync`, `HireWithSaleGoldAsync`
and their steps), `RepairService.RepairAsync`, `RestockService` (`BuyPotionsAsync`, `BuyScrollsAsync`, `BuyKeysAtKeyVendorAsync`,
`BuyKeysAsync`, `CubeRejuvenationsAsync`), `StashService` (`TakeAsync`, `StoreTreasuresAsync`, `StoreStackedAsync`, `OpenAsync`,
`TakeUpgradesAsync`, `SwapOutWorseAsync`), `TownPortalService` (`TownPortalHomeAsync`, `TakePortalBackAsync`,
`EnterTownPortalAsync`, `OpenPortalHereAsync`, `ReturnThroughPortalAsync`, `CastTownPortalAsync` and the step clear of the
arrival) with `ITownPortalTrips`, `TownTripCheck.SellingTripAsync` and `CubeUpgrades.RunAsync`. Items: `BaseHunter`
(`InspectShopsAsync`, `HuntBasesAsync`, `BuySwapCurseAsync`) and `RunewordCrafter.MakeAllAsync`/`MakeAsync`. Interaction:
`NpcInteractor` (`TalkToAsync`, `OpenDialogAsync`, `CloseDialogAsync`), `ObjectInteractor.UseObjectAsync`, `LootCollector`
(`PickUpNearbyAsync`, `RecoverQuestItemsAsync`), `ShrineUser.UseNearbyObjectsAsync`, `Cinematics` (`WaitThroughCinematicAsync`,
`SkipArrivalAsync`, `SkipEndAsync`) and the steps' `NpcDialog.OpenAsync`/`CloseAsync`. Session: `IGameLifecycleHandler`'s
`BeforeLeavingAsync`/`AfterEnteringAsync` (a `ValueTask`, the handlers awaited in their order), `GameEntry` (`PassTitleScreenAsync`,
`SelectOfflineCharacterAsync`, `EnterFromCharacterSelectionAsync` and its waits) and `GameSessionManager` (`NewGameAsync`,
`NewGameOnAsync`, `StartFromCharacterSelectionAsync`, `LeaveForOnlineSelectionAsync`, `SaveAndExitAsync`); with them stage 62's
departures closed: `Retreat.ToTownAsync` (the portal home and the walk home awaited), the portal opened where a boss is
first seen (`BossRounds.FightAsync`'s `whenFound`, now a `Func<CancellationToken, Task>`), `DeathRecovery`'s new game, the
doors (`DoorService.OpenInWayAsync`/`OpenBlockingAsync`), the walk's loot and shrine interjections and the travel's legs
(the portal trips and the new game) awaited. Each wait is `await clock.DelayAsync` with the same duration and name, a token
passed down; nothing else changed. Seams: `ILegacyNavigation` (`UseObjectAsync`, `InteractAsync`, `CloseDialogAsync`),
`ILegacyMovement.DrinkIfNeededAsync`, `ILegacyWalk.PickUpNearbyAsync`/`UseNearbyObjectsAsync`, `ILegacyMercenary.TravelToAsync`,
`ILegacyNpcDialog.OpenDialogAsync`/`CloseDialogAsync`, `ILegacySession.CloseDialogAsync`, `ILegacyRetreat.TownPortalHomeAsync`/
`TravelToAsync`, `ILegacyAgent.TownPortalHomeAsync`, `ILegacyTownPortal` (`UseObjectAsync`, `InteractAsync`, `DrinkIfNeededAsync`,
`FightNearbyAsync`, `TeleportToAsync`) and `ILegacyTownServices` (`CloseDialogAsync`, `UseObjectAsync`, `PickUpNearbyAsync`);
the bot answers them with the library's async members (the click through memory as `ClickTargets.InteractAsync`, its
`Interact` bridging it). The SampleBot's forwarders and callers (`UseObject`, `TalkTo`, `OpenDialog`, `CloseDialog`,
`UseNearbyObjects`, the portals, the pick-up, the cinematics, the cube, the shops, the gold, the identify, the repair,
the restock, the stash, the mercenary, the base hunt, the runewords, the new games of the quests and farming, and the
title screen and character selection in Program.cs) call them through `SyncBridge.Run`, one call each, until their own
stages. Departures, and why: `TownTripCheck.NoRoomFor` stays synchronous and bridges `SellingTripAsync`, as it is asked
inside the pick-up's filter (a LINQ predicate); `CorpsePickupHandler`'s async members run its verbatim synchronous bodies
(the corpse's pickup is the bot's `PickUpCorpse`) and return a completed task; the bot's `ClosePanels`, `ClearCursor`,
`MakeRoomFor`, `PickUpCorpse`, `HealInTown`, `SellingVisit`, `SellLootToSmith` and `ClickUnit` behind the seams stay
synchronous (bot code, the activities' stage); `ILegacyQuestSteps` and `ILegacyActQuests` and `GameAgent`'s other steps
stay synchronous until stage 64, the bot bridging the library's async members behind them; `ObtainRunewordActivity`
bridges the crafter until stage 64. Tests: the interaction's, the portals', the retreat's, the death's, the doors', the
items' and the travel's tests await the async members (`Assert.ThrowsAsync` where a throw is expected); the fakes of the
changed seams, of `IGameLifecycleHandler` and of `ITownPortalTrips` answer the async members around their recorded
bodies; new: the retreat hands its token to the portal home and to the walk home, and the trip back through the portal
hands its token to the portal's click. The touched classes' tests (277) and the architecture tests pass. Built and
unit-tested only, as this run asked.
Deferred live check: a full town visit under `--trail` (the stash's gold, Cain's identify, the repair, the potions,
scrolls and keys bought, the mercenary hired or geared, the cube's upgrades and rejuvenations, the shops looked over and
the base hunt, a runeword made when the runes are there, the dialogs opened and closed, the portal back taken) and a
death (Esc, the new game with its handlers in order, the portal forgotten, the skill keys bound, the corpse picked up and
"all her gear is back"); in the log no new Idle or Slow lines (compare the town's waits, "UseObject", "TalkTo",
"OpenDialog", "PickUpNearby", "TownPortalHome", "NewGame" and "SaveAndExit" with stage 1's baseline), the heartbeat's gap
log silent during the town's waits, the idle log naming those waits as the bot thread's, the panel's steps named as
before, and the stop key (End) honoured mid-visit.

## Stage 64: Async: Activities, Quests, Goals

The same; delete `SyncBridge`. *Verify:* a live run of Acts 1 and 2.

*Done:* the activities (`IActivity.RunAsync`, `ITownTask.RunAsync`, `QuestActivity.RunAsync`/`RunQuestAsync`,
`RewardsActivity`, `TravelEast`, `ObtainRunewordActivity`), the quests' steps (`QuestSteps.RunAsync`, the steps' bodies
and `VisitAllPresets`'s `Func<ObjectId, CancellationToken, Task>`), the goals (`GoalRunner.RunAsync`, the interrupt
handlers' `HandleAsync`) and `GameAgent` are asynchronous, as are the seams they call (`ILegacyQuestSteps`,
`ILegacyActQuests`, `ILegacyGoalRunner`, `ILegacyAgent` and the rest stage 63 left synchronous); the SampleBot's
`IQuest.RunAsync` and every quest, `ChoresTask` (its run a `Func<TownVisit, CancellationToken, Task<TownTaskResult>>`,
with async `Do` and `Changes` beside the synchronous ones), the bot's forwarders (`ClosePanels` aside),
`CorpsePickupHandler`, the skill keys' handler, `AgentScript` and Program.cs's calls are awaited. `World/SyncBridge.cs` and
its tests are deleted; every `SyncBridge.Run` became an `await`, each wait in an async method
`await Clock.DelayAsync` with the same duration and name, a token passed down. BannedSymbols.Waits.txt bans blocking on a
task with no exception left. Departures, and why: `NpcDialog.ChooseOptionUntilAsync` and `ChooseOptionByKeysUntilAsync` (the
first forwarded by `ShopService.ChooseOptionUntilAsync`) take an awaited check, as `TravelEast`'s check waits through the closing
cinematic; the `Func<bool>` overloads forward to them (a new name, as RS0027 forbids two optional-token overloads).
`LootCollector.PickUpNearbyAsync` gathers the wanted items in a loop in the inventory's order, not a LINQ filter,
because `IsWantedAsync`/`TownTripCheck.NoRoomForAsync` await the selling trip; the order after it is unchanged.
`ILegacyAttack`/`ILegacyMovement.SkillKeyFailedAsync` and `ILegacyTownPortal.ClearCursorAsync` became asynchronous (the
bot's bodies wait). `ILegacyNavigation.RepairTripIfDue` stays synchronous (it only sets a flag). `TimedTeleportAsync`
adds to a `StrongBox<double>`, not a `ref double` (CS1988). The SampleBot's synchronous code that still sleeps (the
overlay's thread, the probes' local functions) keeps `Clock.Sleep`. Program.cs's top-level statements pass
`CancellationToken.None`, until the host's token of stage 65. The test fakes answer the async members around their
recorded synchronous bodies; `FlowSafePointTests` block the bot's thread on its flow by hand, as the main thread is under
an async Main. Tests: every test awaits the async members (`Assert.ThrowsAsync` where a throw is expected; the walk's
and the travel's callbacks inside an errand, a pick-up or a leg are `Func<Task>`); new: `AsyncAllTheWayTests` (no
`SyncBridge` type or call, the ban names no exception, the activities', town tasks', handlers', runner's and quests' runs
return a task and take a token). The solution compiles; the automation tests outside the Maps oracles pass but for
`DecisionGoldenTests.Teleport_decisions`, which fails the same at the stage's start (its `NextTeleport` is gone from the
bot since an earlier stage). Built and unit-tested only, as this run asked.
Deferred live check: a run of Acts 1 and 2 under `--trail` (every quest of both acts, the town visits, a death if one
comes, Travel East to Lut Gholein with Warriv through the closing cinematic, the pick-up sending her to sell when
she has no room); in the log no new Idle or Slow lines against stage 63's run, the heartbeat's gap log silent, the
idle log naming the waits as the bot thread's, the panel's steps named as before, and the stop key (End) honoured
mid-quest.
