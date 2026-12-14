# Phase A: safety net

(Each stage as it was planned, then what was done. Where one says *scoped*, section 7.3 has what came of it.)


## Stage 1: Baseline and test project

Create `tests/D2Dotnet.Automation.Tests` (xUnit, net10.0-windows, references
SampleBot; add `InternalsVisibleTo("D2Dotnet.Automation.Tests")` to SampleBot.csproj; a test-only grant, not a
bridge between products) and add it to `D2Dotnet.slnx`. Record a baseline: a `--trail` run from the Den of Evil
to Andariel, with its Idle/Slow lines and teleport hop telemetry saved as `tests/baselines/act1.txt`.

*Working:* no production change. *Verify:* the empty test project runs in CI; the baseline file exists.

*Done:* the character was past Act 1 Normal (a level 56 Sorceress in Nightmare), so `act1.txt` records what she
did then on the stage's build: town chores, Khalim's Will at Travincal, and three Countess runs through the Act 1
Black Marsh, Forgotten Tower and Tower Cellar. `tests/baselines/baseline.sh <run.log>` makes such a file from any
run log, so a later stage's run is compared in the same form. CI ran on ubuntu-latest and failed at the build (the
SampleBot targets net10.0-windows); it runs on windows-latest now, where the new test project runs.

*Problems the baseline run showed* (it is the old code's run: 391 Idle lines over 200 ms, 7 Slow lines). Fixed at
their root before the stage closed, each in its own `behaviour:` commit with its evidence: the 27 s beside Asheara
(and 5 s at the start) was `Runewords.Wanted` writing every made-up base into `known-sockets.txt` (438 of its 772
lines) and reading the inventory again for each of hundreds of bases, now 274 ms; the five ~1 s "Slow attack
start" lines were `AimHeightFor` searching the screen for a new kind of monster's height while the hook already
holds the target as the hovered unit, now skipped with the hook in; "walking to on through KurastDocks" reads
"walking on through KurastDocks". The run after them (run1367) had no Slow line, 14 kills without a slow start, and
a longest town Idle of 10 s (the game's start) instead of 41 s. *Open, each with its plan:* (a) the High Council
in Nightmare: big blows (76% to 20% in 2 s) right after a Teleport cast that did not move her, so retreats and new
games, and Khalim's Will takes several tries. The retreats are the rule written for the Council (out at 60% with a
SuperUnique near; Act3TheBlackenedTemple's first try was that rule at 57%, life lost picking up the flail), not a
wasted trip; the failed casts are the defect, and their line now logs her modes and the hovered unit, to find why
before stage 28 (mobility) moves that code. (b) 3 to 6 s at each vendor while the shops are looked over (dialog,
goods read, fixed sleeps), and 6 to 15 s "across a load" at each waypoint: cut at stages 22 and 37 (vendor panel,
town pipeline), measured against this baseline. (c) Idle stretches of 0.2 to 2.6 s inside the Council fights
(curse dodging, hit recovery): at stages 34 to 36 (combat). A later stage's run must not add to these.

## Stage 2: Snapshot recorder

Add `SnapshotRecorder` and a `--record` flag to SampleBot. It writes each `GameSnapshot`
read plus every input sent as JSON lines under `%LOCALAPPDATA%\D2Dotnet\recordings`, through a bounded
`Channel` drained on a background thread, with a source-generated `JsonSerializerContext` in the SampleBot (the
library stays reflection-free).

*Working:* opt-in only. *Verify:* a `--record --trail` run through Act 1 shows no new Idle/Slow line over the
baseline; a recording replays into `FakeGameState` in a test.

*Done:* the bot never reads a whole `GameSnapshot`: it reads the parts it needs (`ReadMainPlayer`, `ReadInventory`,
`ReadMonsters`... about 400 sites, the overlay's thread too). So the recorder sees every part as it is read: the
library's `GameReader` got an `Observer` (`IGameReadObserver.Observed(read, value)`, a null check when none is set)
called by each public read (`ReadSnapshot` included, and the missiles and level warps, which are no part of a
snapshot). A review found the first cut had left out the reads outside the snapshot's parts, two of which the bot
decides on: `IsInGame` (the game-session flow) and `ReadRoomCollisions` (the live collision laid over the walk grid
twice a second). They and the rest (`IsPlayerInWorld`, `IsOnline`, `IsLegacyGraphics`, the character names,
`ReadOnlineGame`, `ReadTerrorZones`, `ReadLevelRooms` and the diagnostic reads) are observed now too; a room's
collision words are written as base64, and `FakeGameState` puts each into the snapshot or keeps it
(`RoomCollisions`, `LevelRooms`, `Last` by name). Inside `ReadSnapshot` these are read unobserved and seen in
the snapshot. `SnapshotRecorder` (SampleBot) is that observer: the reading thread only hands the value to a bounded
`Channel` (a full one drops and counts, never waits); its own background thread serializes with the
source-generated `RecordingJson` (computed properties left out, a `StatList` as `[stat, value(, layer)]`) and
writes a line per part, a part read again unchanged written once. The inputs go through `RecordedGameInput`, a
decorator of `IGameInput`, and `ClickTargets.Interact` notes the unit it makes the hovered one ("Target"). Files are
`%LOCALAPPDATA%\D2Dotnet\recordings\<yyyyMMdd-HHmmss>.jsonl`, kept two days within 1 GB like the trails.
`SnapshotRecording.Read` reads them back (a last line cut short by a stop is left out), and the test project's
`FakeGameState` replays them: each part read put into the snapshot of that moment (`Moments` for stage 3), the
inputs kept in order. `SnapshotRecorderTests` round-trip every part; a live recording is replayed by the same test
project with `D2DOTNET_RECORDING=<file>` (none is committed: it holds the character's and the game's names).

*Live proof* (`tests/baselines/stage2-record.txt`): a `--record --trail` run of the Act 1 Nightmare Countess rune
runs, the route of `act1.txt`'s second half (Act 1 Normal is past for her). Its first 10 minutes made a 50 MB
recording of 9,112 entries (7,852 reads, 1,260 inputs, 0 dropped) that `A_live_recording_replays` replayed into
`FakeGameState`. Its Idle and Slow lines are the baseline's kinds and sizes: town Idle at most 11 s (baseline 41 s),
field 4.7 s (6.8 s), across a load 32 s (37 s). It has no Slow line of a kind the old code's runs lack (the 54 s
"picking up on the way" held a town trip to sell, logged on its own). `baseline.sh` had missed the
`Slow: ... on the way` lines (it looked for `Slow ` with a space); it counts them now, and `act1.txt` was made again
with them (17 Slow lines, not 7). The recordings cost about 300 MB an hour, and all of them stay within 1 GB.

## Stage 3: Golden tests of today's decisions

Over the recordings, pin `ClassCombat.Choose/StopsAtFirstHit/CanHurt`,
`CharacterBuild.NextStat/NextSkill`, `NextTeleport/CanTeleportBy`, `MakeRoomFor`, `IsWanted`,
`ItemRules.Score/IsUpgrade/IsToSell`, `Runewords.BestFor/Wanted`, the `QuestRunner.Next` order and
`Shop.BeltLayout`. Methods that need a `Bot` get a test-only `Bot` built on `FakeGameState` + `RecordingGameInput`.

*Working:* tests only. *Verify:* each test fails when the decision it pins is changed by hand.

*Done:* `tests/D2Dotnet.Automation.Tests/Golden`. A `Bot` reads through its `GameReader`, a sealed class over a game
process, so a test-only `Bot` could not be built on `FakeGameState` with tests alone: the library got one seam,
`IGameReadSource` and `GameReader.Source` (when set, each public read answers from it and reads nothing of the
process; null in the bot, one null check per read, no behaviour change).
`TestBot` builds a real `Bot` whose reader answers from a `ReplaySource` (a recorded moment, with the player, menus,
quests, inventory, monsters or map put in its place for a variation), whose input is a `RecordingGameInput` (kept,
sent nowhere; a test can answer an input as the game would) and whose window is a hidden 1280 by 720 one. The
moments are `Golden/moments.jsonl.gz` (450 KB): 68 moments (35 fights, 12 with loot on the ground, 12 in town, 9 in
the field) picked from two live recordings of the Act 1 Nightmare Countess runs and town visits by
`GoldenMomentsExtraction` (`D2DOTNET_EXTRACT_GOLDEN=<recordings>`), each moment the parts of the game state then,
written as a recording, the character's name and portal owners replaced by "Golden", the online game and the
character screen's names left out. `DecisionGoldenTests` asks each decision over them and writes the answers, a line
each, to `Golden/<decision>.txt` (`D2DOTNET_UPDATE_GOLDEN=1` writes them anew: for a `behaviour:` commit, the
change read in the diff): `ClassCombat` (Choose with and without a target, StopsAtFirstHit, ResistanceAgainst, CanHurt,
Melees at each fight, as recorded and with her mana gone), `CharacterBuild` (at each moment, and a character with no
points spent at levels 1 to 75, her points spent one after the other as the build asks), `Teleport` (CanTeleportBy over
the subtiles round her for two window shapes; NextTeleport and the path it finds to the level warps and far points
round her), `MakeRoomFor` (the first item dropped for 1x1 to 2x4, with and without kept items, from each recorded
inventory; the test stands in for the game: the inventory key opens the panel, a click into it lifts the item),
`IsWanted` (each item on the ground, and a potion of each kind at her feet with 0 to 12 carried; the selling trip a
valuable item with no room starts is left out), `ItemRules` (Score, Gain, IsUpgrade, IsToSell, and IsToSell as if
carried, of every item seen; what she wears with 1 to 15 more Vitality or Fire Resistance), `Runewords` (BestFor of
every base seen, Wanted at each moment whose runes or gear differ), `QuestRunner` (the order of the quests; Next at
each town moment and with the quests done up to each quest of the game, the Countess runs due and waiting) and
`BeltLayout` (each act's town, nothing done, all done and each poison or thawing boss next). Private members are
called by reflection, so no visibility changed; a move renames the call, not the answer. The data is the installed
game's (Blizzard's tables are never committed): where it is not installed (CI) the golden tests are skipped with the
reason (`GoldenFact`, a fact that sets its Skip), so a run shows that nothing was checked rather than passing; the
game's data cannot go to CI, so they are run on a machine with the game, before each move is pushed. They take a minute. The decisions read what the bot has learned (`known-sockets.txt`
for a base whose sockets do not read, `respec-used-*.txt`, `too-hard-to-level.txt`), and a socket count a recorded
item shows is written to `known-sockets.txt` as the bot would write it: so the tests are kept off the live bot's
files. The bot's files are found through `BotFiles.Folder` (`%LOCALAPPDATA%\D2Dotnet`, or the folder
`D2DOTNET_DATA` names, read once); the test assembly's module initializer (`BotDataFolder`) points it at a new
folder of the test run holding a copy of `Golden/data` (those stores as they were when the answers were written),
so an answer changes only with the code or that committed copy, and what a test writes lands in the copy. The
replaced name keeps the files named by the character (waypoints, Cairn Stones) out. Stage 13 makes these stores.
The quest list is static and the
Countess quest keeps its target and next round in it (a mutable static for `NoMutableStaticsTests`): the test resets
them before each question. *Verify* (15 decisions changed by hand, one at a time, each test run, the change undone):
Choose with a pack of 4 round the target instead of 3, StopsAtFirstHit with the pass-over skills inverted, CanHurt
immune from 50 resistance instead of 95, NextStat's Strength only while strictly below the rest, NextSkill's step
reached only past its level, CanTeleportBy 30 across instead of 34, NextTeleport walking a last hop under 30 instead
of 8, MakeRoomFor's potion costing 1 instead of 3, IsWanted's potion reserve 3 instead of 11, a belt row's Score 12
instead of 10, IsUpgrade needing 5 more gain, IsToSell keeping normal items, Runewords worth making from 600 instead
of 8, Next taking the last quest not done, and BeltLayout's antidotes only past 4: every one failed its test, naming
the first line that differs. (The first cut missed the potion reserve, the upgrade margin and normal items to sell:
the moments held no carried potion count near 11, no gain near the margin, no normal item carried; the potion, gain
and carried variations were added for them.) *Found:* `Choose` returns `AttackSkill` (0) instead of null when no
attack skill is usable (her mana gone) and the target is weak or in a pack: the `FirstOrDefault()` of an empty list
is a default tuple whose skill 0 passes `is { Skill: not SkillId.None }` (None is -1). The burst then right-clicks
with whatever her right skill is (Teleport) instead of the left skill. Pinned as it is here; fixed at stage 6 (f).

## Stage 4: Architecture tests and banned APIs

Add `LayeringTests`, `NoMutableStaticsTests` and
`NoSwallowedInterruptsTests` in report-only mode (they print and pass). Add `Microsoft.CodeAnalysis.BannedApiAnalyzers`
with a `BannedSymbols.txt` banning `SetCursorPos`, `SendInput`, `mouse_event`, `keybd_event`,
`SetForegroundWindow` and `SetFocus` everywhere except `InputHook.cs` (enforced now).

*Working:* no behaviour change. *Verify:* build green; adding a `SendInput` import fails the build.

*Done:* BannedApiAnalyzers bans a member by its documentation id, which names the type that declares it, so it
cannot see a P/Invoke a file declares for itself (`[DllImport("user32.dll")] static extern uint SendInput(...)` in
any class): a ban of `M:*.SendInput` matched nothing, and a ban of a CsWin32-style `Windows.Win32.PInvoke.SendInput`
without its parameters matched nothing either (both tried). So the ban is in two parts, both wired into every
project by `Directory.Build.props` and both errors. `BannedSymbols.txt` (BannedApiAnalyzers 5.6.0, RS0030) holds the
framework members that move the pointer, type or take the focus: `Cursor.Position` and `Cursor.Clip`, `SendKeys`,
`Control.Focus`, `Form.Activate`. `BannedNativeImports.txt` holds the native APIs, read by the repository's own
analyzer `analyzers/D2Dotnet.Analyzers` (`BannedNativeImportAnalyzer`, D2D0001): any `DllImport` or
`LibraryImport` whose entry point (or name, when none is given; an A or W suffix is the same API) is listed fails
where it is declared, generated code included (CsWin32's imports), a partial `LibraryImport` reported once. The
list is the plan's six plus the rest of `NoRealInputTests`' list (`SetPhysicalCursorPos`, `BlockInput`, `ClipCursor`,
`AllowSetForegroundWindow`, `BringWindowToTop`, `SwitchToThisWindow`, `SetActiveWindow`). `InputHook.cs` needs no
exemption: it names these APIs only as strings to `GetProcAddress` (to block the game's own calls), which is no
import, so none was made. *Verified:* a probe file in the SampleBot with a `LibraryImport` of `SendInput`, a
`DllImport` of `SetForegroundWindow` under another name (`EntryPoint`), a `LibraryImport` of `keybd_event` and a
generated `Windows.Win32.PInvoke.SetCursorPos` failed the build with D2D0001 on each; one setting `Cursor.Position`
and `Cursor.Clip`, calling `SendKeys.SendWait`, `Focus()` and `Activate()` failed with RS0030 on each; without it
the solution builds. The three tests are in `tests/D2Dotnet.Automation.Tests/Architecture`, each with an
`Enforcing` constant (false) that its stage flips: they print through the test output and pass
(`--logger "console;verbosity=detailed"` shows it). `LayeringTests` reads the `using` directives of each file by
the namespace it declares (section 3.2's table; same layer and below allowed, cross-cutting only L1, the
`Migration` seams free, a namespace the table lacks an offence) and that the facts library uses no automation
namespace: 102 facts files today, no offence (no automation project yet). `NoMutableStaticsTests` reads the
compiled assemblies (D2Dotnet, SampleBot, and each automation assembly once beside the tests), leaving out
constants, compiler-made types and fields, and source generators' types: 239 today (152 in D2Dotnet, mostly the
map engine's tables and arrays; 87 in the SampleBot: `Bot.Step`/`Where`, `InputCount`, the overlay's feeds,
`GoldFarmQuest`'s fields, the `HashSet` and `Dictionary` tables). `NoSwallowedInterruptsTests` reads the SampleBot's
and the automation projects' sources with comments and strings blanked: of 73 catch clauses, 16 take every
exception, interrupts included (`Bot.cs:1197`'s `when (e is not BotStopped)` among them, and the overlay's and
probes' bare catches), and 30 catch an interrupt by name, which only an `IInterruptHandler` may from stage 51. A
filter passes when it carries `is not AutomationInterruptedException`, rejects each of today's interrupts by name,
or accepts only named exceptions that are none of them.

## Stage 5: Split Bot.cs into partial files

`Bot.cs` becomes `Bot.Core.cs`, `Bot.Travel.cs`, `Bot.Waypoints.cs`,
`Bot.Walk.cs`, `Bot.Teleport.cs`, `Bot.Fight.cs`, `Bot.Monsters.cs`, `Bot.Objects.cs`, `Bot.Portals.cs`,
`Bot.Loot.cs`, `Bot.Survival.cs`, `Bot.Retreat.cs`, `Bot.Tables.cs`, `Bot.Diagnostics.cs`, `Bot.Exceptions.cs`.
Text is cut and pasted, nothing else.

*Working:* same class, same members. *Verify:* `ildasm` output of SampleBot.dll before and after differs only in
member order; a short live run.

*Done:* each of the class's 272 member chunks (a member with its comments, or a run of fields with no blank line
between them) went whole, in its old order, to the file of its concern; the section markers (`// ---- Fighting ----`
and the rest) went with the first chunk after them. Where a section mixed concerns the chunks were split by member:
`Enemies`, `GivesExperience`, `ShocksWhenHit`, `IsImmune`/`IsDeadly`/`Resistance`/`InTheWay`, `PresetMonster` and the
aim-height calibration in `Bot.Monsters.cs`; the doors in `Bot.Objects.cs`; death and the corpse, the belt refill and
the mercenary in `Bot.Survival.cs`; `ExitAndRetry`, `SellingTrip`, `GoRepairWhenBroken` and `Retreat` in
`Bot.Retreat.cs`; the static tables (`NpcTowns`, `DangerousCurses`, `BossLairs`, `HitAndRun`, `ActBosses`, `Healers`)
in `Bot.Tables.cs`; the input (`Aim`, `Press`, `KeyOf`), `Distance` and the settings properties in `Bot.Core.cs`
with the constructor. The exception types are in `Bot.Exceptions.cs`. Line numbers this plan gives as `Bot.cs:N`
are those of `Bot.cs` before the split (commit e687ef5). *Verified:* ildasm (NETFX 4.8 tools) of both builds,
compared block by block (every method, property, event, field and type as a multiset, the ordinals in
compiler-made names such as `<Fight>b__123_0` and `DisplayClass123_0`, the data-blob addresses and the
state-machine attributes' type-name blobs set aside, since they follow member order): 8714 blocks each, all equal
but the instance and static constructors, whose instructions are the same multiset in another order (the field
initializers run in file order now). No initializer reads another field across files (instance initializers
cannot; the one static that reads another, `HitAndRun` from `BossLairs`, is in the same file, after it). Build
with no warning, the filtered tests green, and a live run on the split build (run2076: Khalim's Will at Travincal,
a Council member killed, out at 49% by the Council rule, then gold farming in the Pit). *Problem the live check
showed,* fixed at its root in its own `behaviour:` commit: on the way from the Black Marsh into the Tamoe Highland
she opened a chest just back over the seam (an object of the Black Marsh, which the game shows from the Highland),
crossed back, and the way to the Pit's entrance was then looked for in the Black Marsh ("Could not find the entrance
to PitLevel1", a town portal and the waypoint, three times in run2076 and in the runs before it); chests and shrines
on the way are now only those of the level she stands in (run2107: Tamoe Highland to Pit Level 1 in 4 s).

## Stage 6: Latent bugs, one commit each

(a) The braces at Bot.cs:94-97 (`Items.Difficulty`/`IsRunewordBase` run on
every `Act` get); (b) the braces at Bot.cs:2569-2571 (`MoveTo(escape[^1])` after a successful teleport);
(c) `AimHeightFor`'s `>= 1` against the documented three misses (4615); (d) the hook null-forgiven under `--plan`
(Program.cs:233-240); (e) `D2_TELERANGE` wrongly exempt from the single-instance mutex (212); (f) `ClassCombat.Choose`
returning `AttackSkill` with no skill usable against a weak target or a pack (found by stage 3's golden tests: the
default tuple of an empty list), so a burst right-clicks her right skill instead of the left skill (its `ClassCombat`
golden lines change with it). Delete the dead `DoorsOnLine` and `Spiral`.

*Working:* each is a `behaviour:` commit. *Verify:* per commit, a live run of the case (a fight with an escape for
b, a door-heavy area for c, `--plan` for d, a fight with her mana gone for f).

*Done:* one `behaviour:` commit for each of (a) to (f), and one deleting `DoorsOnLine` and `Spiral` (nothing called
them). (a) The two lines now run only when the act is generated anew. (b) After a hop away from a boss she stays
where she landed: the walk to `escape[^1]` had taken her from 16 back to 11 from it. (c) Three misses, then low.
(d) Under `--plan` the bot's input is `NoInput`, which refuses every send, made in one place (`InputTo`) for the bot
and the title and character-selection steps; since `--plan` provably sends nothing, it is also exempt from the
mutex now (its own `behaviour:` commit), which is what let it run beside the live bot. (e) `D2_TELERANGE` taken out of
the exemptions; the ones left only read, and beside a bot they install no hook either (g, below). (f) The pick is a `SkillId?`, null when nothing fits, so the choice goes on
to the strongest ready skill (Fire Bolt when only its mana is left, at a pack), else the left skill; `ClassCombat.txt`
changed in the 171 targets of the "no mana" moments (AttackSkill, melees False to left, melees True) and nowhere
else. *Verified:* build with no warning, the filtered tests green (656 and 25). The cases where the live game could
not show them: (c) runs only without the input hook, which the bot never plays without, so `AimHeightTests` holds it
(4, 4, 4, 0 hover probes over four attacks; 4, 0, 0, 0 on the old code); (d) `SampleBot --plan` beside the running
bot printed the plan and exited 0 with nothing refused; (e) `D2_TELERANGE=1` beside it now stops at "Another
SampleBot is running"; (f) with her mana gone she leaves for town (the survival rule, run2254 02:34:30) before a
burst, so the golden file shows it, and the run's low-mana fights (mana 20 to 54) chose Fire Bolt. (b) live in
run2254 (02:31:33, a Council member at 6.1: teleported to 16.1 from it, no walk back; screenshot
`0044-023133-Travincal.jpg`) and run2218. The run's Idle and Slow lines are of the kinds the baseline lists (the
waypoint loads, the Council and Pit fights, "picking up on the way" timing a selling trip); no new kind.
*Seen in the live checks, and fixed (the review of stage 6 found the first three; each a `behaviour:` commit, with
its evidence):* (g) fix (e) stopped short: every look still exempt from the mutex installed the input hook, which
found the running bot's page and released it (its aim and Shift written off mid-play), and released it again on
exit; beside a bot such a look now installs no hook and its input refuses every send, as under `--plan` (live:
`D2_STATS=1` beside the bot printed the stats, exit 0, no "Input hook" line, and the bot played on). (h) A hit
noted on one walk was answered on a later one: set while teleporting in the Pit it survived the game she left, and
she "fought back" at full life in the Rogue Encampment (run2254 02:42:38); the flag is cleared when an outermost walk
starts. (i) The mercenary was not resurrected (run2107, run2254: Kashya's menu said "You do not have enough gold for
that", 22,680 for him at level 55 against her 10,254): the farm aimed at 12,000 or the last price seen, which was
never learnt (the game draws on the stash, so the carried gold read "for 0 gold"); it now aims at what a
resurrection can cost at most, the game's min(int(level²/2) × 15, 50,000) at her level (9,180 at 35, 9,720 at 36,
10,830 at 38 and 22,680 at 55 in the logs match it), and 1,000 more (run2403 onwards: "to 24.520"). (j) A quest the
town chores put first was not done first: they asked for gold farming, and Khalim's Will, picked before them, ran
all the same (run2254 02:30, run2403 03:04, a death at the Council each time); the next quest is looked for again
after the chores, and the one they put first starts without a second round of them (run2471: "Gold farming first"
at 03:19:30, the farm at 03:20:00). (k) An escape hop (fire, lightning, a curse, a boss within 7, Diablo's beam) may
spend the Teleport reserve: in run2254 it refused the hop away from a Council member three times ("No Teleport: not
the mana for it (42)"), she walked, and died; stepping back in a fight keeps it. (l) Repairs she could not pay for:
Charsi's "Repair all equipment: 2030" against 1,809 gold failed at every visit, twice a visit, and a broken armour
took her out of the Pit for it twice in three minutes (run2488, run2524); no repair is tried again with no more gold
than at the last failure, and no trip out of gold farming is made for one (run2554: one try a visit, "gold 1.809",
then "1.989" after a round). (Leaving the Pit at 33% with 17 monsters about, run2254 02:41:20, is the survival rule
doing its work, not a fault.) *Verified:* build with no warning, the filtered tests green (656 and 25), the bot
playing after the last swap. *Open, with why they could not be closed here:* (1) the ~1 s "Slow attack start" lines
(run1807 three, run1904 seven, run2040 one, run2218 two; 842 to 1,091 ms) did not come back in any run of this
stage's builds (run2254's 105 kills, and the runs after it), so their cause cannot be read yet; the line says the
collector's pauses and now the time of each part of the choice, and the code they run has no wait in it, so the
next one names the part. (2) The Travincal deaths keep one cause: Teleport casts that do not move her (41 in the
logs; 34 show her in mode 1 the whole time, the cast never begun, 4 in 10 then 1, 3 in 4 (hit) then 1), so the
game takes no cast and the reason is not in the log yet; stage 28's planner takes it with the movement it owns.
(Seen in the live checks besides, outside this stage's code: a second, stale supervisor runs the main checkout's bot
and races this one after each swap.)
