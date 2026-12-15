# Phase H: host, tools, overlay, cleanup

(Each stage as it was planned, then what was done. Where one says *scoped*, section 7.3 has what came of it.)


## Stage 65: Generic Host

Program.cs becomes section 9; `BotOptions` from configuration with the old flag names;
`GoalHost`; Watchdog, HangProbe, IdleMonitor and ProofTrail as hosted services; the exit codes kept.

*Working:* `supervise.sh` runs the same exe. *Verify:* a cold start (launch, title screen, offline character,
game) and a full act.

*Done:* Program.cs is the Generic Host (`Host.CreateApplicationBuilder`, Microsoft.Extensions.Hosting in the SampleBot
alone): `BotOptions` bound from the section `Bot`, the command line by its old flag names (`BotOptions.Arguments` turns
each flag into `--flag=true` and the first word that is no flag into `--install=<folder>`, then `AddCommandLine` with
`BotOptions.Switches`, as `AddCommandLine` alone takes the word after a flag for its value), D2_RUN and D2_HANG through
`BotOptions.FromEnvironment`; the host's own log providers cleared (the bot's lines are `Bot.Log`'s), `ValidateScopes`
and `ValidateOnBuild` on. `GoalHost` (a `BackgroundService`) runs Program.cs's run moved verbatim into `GoalHost.Run.cs`
(the offline probes, the launch, the hook, the title screen and the character selection, the game's provider and the
bot, the probes, the run) with the host's stop token, then stops the host; `GoalHost.ExitCodeAsync` gives Program.cs
the run's exit code, kept as it was (0 done, 1 not started, 2 stopped or fled; 1 too when Ctrl+C, the host's stop,
cancelled the run), and throws a failed run's exception again, so the process ends on it as before
(`BackgroundServiceExceptionBehavior.Ignore`: the host neither logs nor swallows it). The watchers are hosted services
of the SampleBot (`BotHostedServices.cs`), their bodies moved verbatim from Bot.Diagnostics.cs: `Watchdog` (the 45 s
watchdog and the heartbeat's gap log of section 7.1), `HangProbe`, `IdleMonitor` (with `IdleWaits`) and
`ProofTrailService` (`--trail`, `ProofTrail.Stop` as the host stops); each registers with `RunningBot` as the host
starts, and `GoalHost` calls `RunningBot.Started(bot)` on the bot's flow right after `Clock.BeatOn`, where Program.cs
started them, so the idle log's "bot thread" is still the one whose waits are the heartbeat's safe points.
`ProcessTuning` (D2Dotnet.Automation.Windows, section 8.1: the 1 ms timer and no system sleep, undone on dispose) is
made by Program.cs on the main thread. Departures, and why: the game's provider (process, reader, window, input, bot,
quests) is still built inside the run once she is in a game, not in the host's container, as its singletons exist only
after the launch, the hook and the character selection (section 7.3's steps 1 and 2; merging them into one container
is for the game scope's rework); the watchers stay the SampleBot's, not D2Dotnet.Automation.Diagnostics', as they read
the bot (its reader, monsters and screenshots) and the library never references Microsoft.Extensions.Hosting; section
9's `AddWindowsGameInput`, `AddProofTrail`, `AddOverlay` and `AddActivity` registrations wait for their stages (the
overlay is stage 68). `ProcessTuning` is made before the offline probes too (before, only after the hook), and
`SetThreadExecutionState` must be called from the main thread: it is the calling thread's, and the run now goes on
pool threads. The trail starts with the other watchers, just before the missiles' line and the overlay (before: just
after the overlay). The game's folder is the first word that is no flag (before: the first word left once the known
flags were taken out, so an unknown `--x` or `--ui-flags` first was taken for the folder). The probes' other D2_*
variables are still read where they are, until stages 66 and 67. Tests: `GenericHostTests` (no arguments are the old
defaults; each old flag sets its option alone; flags side by side never take each other as a value; the game's folder
wherever it stands; unknown words left out; D2_RUN and a whole D2_HANG from the environment, anything else ignored;
the watchers start with the bot in registration order, at once when the bot already plays, on the starter's thread);
`GameClockTests` reads `IdleMonitor.IdleWaits`; `NoSwallowedInterruptsTests` names `GoalHost.Run.cs` for the run's
catches. The solution compiles; the new and architecture tests pass. Built and unit-tested only, as this run asked.
Deferred live check: under `supervise.sh` with `--trail`, a cold start (the game closed: launched through Battle.net,
the title screen passed, the offline character selected, a game entered) and a full act; the console shows the bot's
lines only (no host lines); the trail folder appears with a picture every 3 s and at each key moment; the watchdog,
hang probe, heartbeat gap and idle lines appear as before (the idle lines still naming the bot thread's waits;
`D2_HANG=50` proves the watchdog after 45 s and the hang probe among monsters); `--plan` beside the running bot still
runs read-only; the exit codes (End: 2 with the "Stopped:" line; Ctrl+C: 1 with "Stopped: the host is stopping.";
another bot running: 1); and the computer does not sleep during a long run (`powercfg /requests` lists the SampleBot).

## Stage 66: Tools I

`D2Dotnet.Tools` with `IDiagnosticCommand { Name; bool SendsInput; RunAsync }`; the offline probes
(D2_LAYOUT, D2_FILES, D2_COLUMNS, D2_ROWS, D2_TYPES, D2_ACTMAP, D2_LEVELMAP, D2_ROOMS, D2_RAW, D2_PRESETS,
D2_ACT2) and the read-only live ones. The single-instance lock is taken exactly when `SendsInput` is true.

*Verify:* each command against the install; a read-only probe while the bot runs.

*Done:* `src/D2Dotnet.Tools` (net10.0-windows Exe, run from the repository with `dotnet run --project
src/D2Dotnet.Tools`; it was made a dotnet tool `d2dotnet`, which cannot be packed for net10.0-windows, so it is none; referencing Automation and
Automation.Windows, in D2Dotnet.slnx). `IDiagnosticCommand { Name; Usage; SendsInput; RunAsync(DiagnosticContext,
DiagnosticArguments, CancellationToken) }`; `DiagnosticCommandRunner` runs the command whose name the first words spell
(the longest), the rest parsed as positional words and `--option value`/`--option=value`/bare switches, `--install
<folder>` the game's folder for every command, and takes the single-instance lock (`ISingleInstanceLock`;
`MutexSingleInstanceLock` is the SampleBot's `Local\D2Dotnet.SampleBot`) exactly when `SendsInput` is true, refusing
with the SampleBot's "Another SampleBot is running; stop it first." (exit 1) when it is held; `d2dotnet help` (or an
unknown command) lists the commands. Moved verbatim with their comments, the console the context's output: `d2dotnet
data layout|files|columns|rows|types` (D2_LAYOUT, D2_FILES, D2_COLUMNS, D2_ROWS, D2_TYPES), `d2dotnet map
act|level|rooms|raw|presets|act2` (D2_ACTMAP, D2_LEVELMAP, D2_ROOMS, D2_RAW, D2_PRESETS, D2_ACT2; the specs keep their
colon form, D2_SEED is `--seed`), and the read-only live probes, those the SampleBot's mutex let run beside a bot:
`d2dotnet probe stats|keys|gear|runewords|path|near|flags|sockets` (D2_STATS, D2_KEYS, D2_GEAR with D2_GEARSTATS as
`--stats`, D2_RUNEWORDS, D2_PATH with D2_BLOCKROW as `--block-row`, D2_NEAR with D2_SCAN/D2_SCANNEXT as
`--scan`/`--scan-next`, D2_FLAGS, D2_SOCKETS). None sends input, so none takes the lock. The SampleBot no longer reads
those variables: their blocks are gone from GoalHost.Run.cs, its mutex lets only `--plan` past, and D2_KEYS's share of
the later bindings block (which D2_KEYS's own block always returned before) went with it, D2_BIND keeping it.
Departures, and why: the live probes cannot use the SampleBot's `Bot`, so `LiveGame` gives them what they read of it,
made from the same library types: the process attached without a hook and the reader with the offsets of the bot's
data folder (`GameOffsets.LoadOrScan`, the offsets' warnings on the error stream), the offline-game check in the
SampleBot's words, `Act` (the generated act; its first read sets the gear's difficulty and runeword bases as
`Bot.Act`'s getter did), `GridHere` (the grid with the loaded rooms' collision laid over it, the differences noted on
the error stream where the bot logged them), `Gear` (`GearEvaluator.FromProfiles` as `Bot.Items`) and `Runewords`
(`RunewordPlanner` over the bot's socket file); the planner takes the `ILegacyTownServices` seam for the player it
weighs for, which the tool answers with `ReadOnlyTownServices` (the player, the town, what she carries read; every
action refused with `NotSupportedException`, as `NoInput` refuses sends), the one implementer of a seam outside `Bot`,
going with the seam. The probes' player read is the reader's, not `Bot.Player`'s heartbeat (a look has no guards to
run). The read-only probes D2_UI_FLAGS/`--ui-flags` and `--walls` stay for stage 67's `re` (the second takes a
screenshot through the bot). Tests: `DiagnosticToolsTests` (the lock taken and let go exactly when the command sends
input; a sender refused beside a bot, a read-only command run; the longest name wins and the rest are its arguments,
`--install` reaching the context; help and unknown commands; duplicate names refused; a missing argument shows the
usage without opening the install; the argument parsing; the mutex lets one holder in at a time; each of the 19 moved
probes is a read-only command of its kind and no SampleBot source reads its variable). The solution compiles; the new,
architecture and host tests pass. Built and unit-tested only, as this run asked.
Deferred live check: against the install, `d2dotnet data layout`, `data files data/hd/ui/fonts`, `data columns levels`,
`data rows levels:Name,Act`, `data types`, `map act Act3:3C4CF825:Nightmare`, `map level` with two points of a level,
`map rooms`/`map raw`/`map presets` (with and without `--seed`) and `map act2 3CF40E7A` print what the D2_* variables
printed (compare with the SampleBot of stage 65 on the same arguments); while the bot plays under `supervise.sh`, each
`d2dotnet probe ...` (stats, keys, gear --stats, runewords, path x,y --block-row, near --scan 1, flags, sockets) runs
beside it, prints as the variable did, installs no hook (no "Input hook" line, the bot's aim and Shift untouched, the
bot playing on in its log and screenshots) and exits 0; `d2dotnet help` lists them; and the SampleBot started with
D2_STATS=1 beside the running bot now refuses with "Another SampleBot is running" (the variable is no longer read).

## Stage 67: Tools II

The input and composite probes (`d2dotnet run goto|visit|home|chores|orifice`) on L3/L4 types;
the raw reverse-engineering probes under `d2dotnet re`. Delete the probes that aim by screen position or write
the hover by hand (D2_HOVERCLICK, 1259-1270).

*Verify:* `d2dotnet run visit Akara`, live.

*Done:* `IGameCommand { Name; Usage; IsRun; RunAsync(GameSession, DiagnosticArguments, CancellationToken) }` in
D2Dotnet.Tools, run in a `GameSession` (the `GameAgent` of the game she is in, the reader, the clock, the walkable grid
of her level, the gear's judgements, the screenshot, the game's services), and `GameCommandRunner` (the longest name the
script's words spell; the words split at line breaks when there are any, else at spaces; words that name no group are a
`run` command, so D2_RUN="act 2" still works). On the library's L3/L4 types, moved with their comments (D2Dotnet.Tools'
`GameCommands`): `run goto <Area:x,y> [--via <Area>]` (D2_GOTO, D2_VIA), `run visit <Area[:via]> [--dump <file>]`
(D2_VISIT, D2_DUMP), `run home` (D2_HOME), `run chores` (D2_CHORES), and stage 59's AgentScript as `run act|quest|travel|
talk|kill|town|runeword|game` (AgentScript.cs deleted; `IsRun`: they run as the bot's run, after the start, her corpse
first, logged "D2_RUN ...: done"). The GameAgent gained what they called the bot for: `Travel.WalkUpToAsync(Point,
arriveWithin = 3)` (the bot's walk with the fight on the way; not an overload of `WalkToAsync`, RS0026) and
`Town.RetreatAsync(reason)` (the bot's own retreat, through a new member of the `ILegacyAgent` seam, which `Bot`'s
public `RetreatAsync` implements). The read-only raw probes are `d2dotnet re ...` of the tool, `LiveProbeCommand`s over
`LiveGame`, run beside a playing bot: `re ui-flags` (D2_UI_FLAGS and `--ui-flags`), `re walls` (`--walls`, its
screenshot `LiveGame.Screenshot`, the window captured read only), `re warps`, `re mercs`, `re cursor`, `re quests`, `re
collision` (D2_COLL), `re levels`, `re level-rooms` (D2_LEVELSCAN), `re room2`, `re room`; `BotOptions` lost `Walls`
and `UiFlags`. Deleted, as they aimed by screen position or wrote the hover by hand (.claude/rules: a unit is clicked through
`ClickTargets.Interact`): D2_HOVERCLICK, D2_CLICKWARP, D2_OPENDOOR, D2_CLICKBOX, D2_SWEEP and D2_HOOK (the hook's call
counts went with it: its body peeked at screen points). The SampleBot reads no D2_* variable by name any more (D2_RUN and
D2_HANG come through `BotOptions.FromEnvironment`). Departures, and why: (1) until stage 69 only the SampleBot can make a
`GameAgent` (it is built round `Bot` and the migration seams), so the tool cannot play the game in its own process:
every command that plays it is, in the tool, a `SampleBotCommand` that starts the SampleBot (`--bot <SampleBot.exe>`,
else beside the tool, else the newest `src/SampleBot/bin/*/net10.0-windows` above it) with the command as its D2_RUN (the
words one a line, the options `--name=value`, the game's folder its first word) and waits for it, its output on the
console and its exit code the command's; the SampleBot references D2Dotnet.Tools and runs the command in a GameSession
round its bot, where the D2_* probes ran (the old probes at once, the scripts as the run). The tool sends nothing itself,
so its `SampleBotCommand`s say `SendsInput` false and take no lock: the SampleBot takes its own single-instance lock and
refuses beside another bot in its own words (the tool holding the lock would have made the child refuse). (2) The probes
that send input but use the bot beyond the agent (its keys, panels, clicks, aim, screenshots) stay the SampleBot's own
`HostedCommands` (moved verbatim out of GoalHost.Run.cs into `IGameCommand`s, their variables options): `run orifice`
(D2_ORIFICE) and `re move [--tele]`, `re moves`, `re telerange [--pixels] [--directions]`, `re tp`, `re trapdoor`, `re
enter <Area> [--step]`, `re hovercast` (the hover override's proof: kept, it holds the hover through the library's
`HoveredUnitOverride`), `re recover`, `re press <hex,...>`, `re hire <n>`, `re emptycube`, `re potstat|potscan|potlists
[--column] [--twice]`, `re states`, `re players`, `re inv [--tables]`, `re stashtabs`, `re bind`; D2Dotnet.Tools names
them (`SampleBotCommands.Hosted`) so the tool lists and starts them, and a test holds the two lists together; stage 69
deletes them with `Bot` ("the probes in Program.cs"). (3) `run chores` goes through the agent's town visit, which sees
the healer first as `--town` does; D2_CHORES went to town and visited it without the healer. (4) `run visit` also takes
someone (`run visit Akara`: to the NPC's town, then up to them where seen, else where the level places them; exit 1 when
not in sight), which the plan's check asks for and D2_VISIT (an area) did not do. (5) An unknown D2_RUN now says so and
exits 2 before the start's three seconds, listing every command. Tests: `GameCommandsTests` (the words and the `run`
default; the runner's pick and its message; scripts are `IsRun`, probes not; `run travel`, `goto --via`, `home`,
`chores`, `visit Akara` and a script's wrong words over the agent tests' rig; a missing argument shows the usage; the
script the SampleBot is given and its round trip; a game command starts the SampleBot found, with the game's folder,
beside a held lock and without taking it; no SampleBot found; the locator; the SampleBot's commands are exactly those the
tool names; every command that plays the game is started by the tool, none of the tool's sends input; each moved
variable is a command and no SampleBot source reads it; the six deleted probes are nowhere); `GameAgentTests` (the walk
to a point, the retreat); `DiagnosticToolsTests`' count kept to stage 66's groups; `GenericHostTests` without
`--walls`/`--ui-flags`; `NoSwallowedInterruptsTests` names HostedCommands.cs for `run orifice`'s NeedTown. The solution
compiles; the new, architecture, host and NoRealInput tests pass. Built and unit-tested only, as this run asked.
Deferred live check: with the bot stopped (or under `supervise.sh`'s hold), `d2dotnet run visit Akara` from another
town or the field: the SampleBot starts (no second one beside a running bot: "Another SampleBot is running"), travels to
the Rogue Encampment, walks up to Akara, prints "At ... from Akara." and exits 0, with screenshots under `--trail` (set
by hand: the tool passes none) or the trail folder showing her beside Akara; `d2dotnet run goto ColdPlains:x,y --via
ColdPlains`, `run home` (by portal, healed), `run chores` (healer, then the chores, the mercenary line), `run visit
BlackMarsh` (the collision dump written, back to town), `run act 1` and `D2_RUN="act 1"` on the SampleBot directly (the
same run, "D2_RUN ...: done" logged), `run orifice` in Act 2 with the staff; a few hosted `re` probes (`re move x,y`,
`re tp`, `re potstat`, `re bind`) print as their variables did; the read-only `re` probes (`re walls` with its
screenshot, `re ui-flags`, `re warps`, `re quests`, `re collision`, `re levels`, `re room`) run beside the playing bot
without disturbing it (no hook line, her aim and play untouched in its log and screenshots) and exit 0; `d2dotnet help`
lists the `run` and `re` commands; Ctrl+C in the tool stops the SampleBot it started and the tool exits with its code.

## Stage 68: Overlay

`D2Dotnet.Overlay` with `LayeredOverlayWindow`, `OverlayRenderer` and the contributors
(WorldMarkers, MovementTrace, ActQuests, EventFeed, CharacterPanel) on events and `IGameState`.

*Verify:* live: the overlay follows the window and shows the panel, the route and the quests.

*Done:* `src/D2Dotnet.Overlay` (net10.0-windows, WinForms, packable 0.1.0-preview with its public API tracked, in
D2Dotnet.slnx). The SampleBot's Overlay.cs moved verbatim with its comments: `LayeredOverlayWindow` (the window,
`Follow`, `Layer`, `Render` and their Win32), `OverlayRenderer` (the game's fonts and every `Draw*`, `Panel`, `Bar`,
`Tree`), `OverlayText` (`Pretty`, `Words`, `Short`). Each frame (about 30 a second) `OverlayHost.Compose` makes an
`OverlayScene` from the `IOverlayContributor`s (`Contribute(OverlayContext)`: the game state, the frame's time, the
scene); the window draws it again only when `OverlayScene.SameAs` says it changed (the old lines, points and
signature), or when it moved. The contributors, their code moved from the Funcs GoalHost.Run.cs gave the overlay:
`CharacterPanel` (the quest from the new `ActivityStarted` event, which the goal runner publishes where it set
`Overlay.Quest`; the step and why from `IActivityReporter`; life and mana; the typed `CharacterPanelModel` instead of
the "stats|", "res|" and "skill|" pipe strings, read once a second and kept while she is not read), `WorldMarkers`
(her halo and the monsters within 30, as `MonsterQueries.Enemies` picks them, ten times a second, none in town, the
side panels' shift of her view), `MovementTrace` (the walk shown 3 s or while she walks, from the step nearest her;
the teleports shown 3 s or while the walk goes where they end), `ActQuests` (the act's strip, once a second) and
`EventFeed` (the five last events from `LogWritten`, the screenshots' lines left out); `Throttled<T>` is their shared
"read at most once per interval". `AddOverlay()` registers them, the host and `OverlayImageStore` (the last frame,
which the screenshots lay over the game's picture; was `Overlay.Frame()`). The SampleBot no longer uses WinForms.
Departures, and why: (1) D2Dotnet.Overlay references Automation.Windows too: the projection of a world position to
the screen is `GameWindow`'s (`GameWindowProjection` behind `IOverlayProjection`). (2) The overlay is not a hosted
service of the host: as stage 65 found, the game's reader and window exist only once she is in a game, so
`AddOverlay()` is called on the game's provider and GoalHost.Run.cs starts `OverlayHost` where it called
`Overlay.Start`; the `EventFeed` is made early (where `Overlay.Add` was subscribed) and registered first, so the lines
logged before the game are kept as before. (3) The contributors read the overlay's own `CachedGameState` over the
reader, invalidated at each frame, not the bot's (cached by the bot's generation, it would hold still between her
waits); each part is read once a frame where each Func read it again. (4) The paths come through `IRouteSource`
(`BotRouteSource` over `Bot.Route`, `RouteAt`, `WalkingTo`, `TeleportRoute`, `TeleportRouteAt`) rather than events:
they are state of the bot's walk and teleport planner, which go with `Bot` at stage 69. (5) A contributor that throws
(a read while the game loads) leaves only its own part out of that frame; before, the Funcs after it were left out too.
(6) The four recent log lines `Overlay.Add` kept (`Recent`, `LastLog`) are gone: nothing drew or read them (they only
made a frame be drawn again, the same picture). (7) The last frame for screenshots is `BotDiagnostics.OverlayImages`
(a static forwarder of the SampleBot's, until stage 69). Tests: `OverlayTests` (the events from the log, five kept, the
screenshots' lines left out, the feed let go; the act's strip; the side panels' shift; her halo and the monsters
within 30 placed, the freed barbarians and the dead left out, none in town, read ten times a second; the walk and
teleport rules and their pixels; the panel's quest, step, why, vitals and facts; the character read once a second and
kept; the typed model and the trees' names and colours; a frame drawn again only on a change; each frame reads afresh
and a throwing contributor leaves only its part out; `Throttled`; `AddOverlay`'s five contributors and an early feed
kept; no overlay left in the SampleBot), `OverlayStepTests` over `OverlayText`, `PackageTests` with D2Dotnet.Overlay.
The solution compiles; the new, architecture, host, package and NoRealInput tests pass. Built and unit-tested only, as
this run asked.
Later (the item view): what she has on her is one view, the same in a town and where she fights, as the game's inventory
has it and not as text: `Possessions` makes an `ItemIcon` of every item she wears, the mercenary wears and she carries
(`Data.ItemDescriber`: every stat in the game's words, what the game folds into damage and defense worked out again by
`ItemEnhancement`), at the game's place for it. `ItemsView` is the pure part: the game's slots and grid (its layout files,
in the pixels of a 2160 high screen) at the largest size at which every part has room (`OverlayLayout.PlaceAll`: the sides,
the middle kept clear), and what is at a point. Worn things are only in the slots of the figure (the mercenary has four),
the bag is a part of its own with its own title. The renderer draws each part once, with the game's own panel, silhouettes
and sockets (`Data.InterfaceArt`, read from the installed game, never in the repository), and copies it each frame.

What the user's pointer is on is told as the game tells it (`Tooltip`, `TipWords`): its title font, colours, sizes and
order of lines, over the item and pushed back on to the screen. The font is an OpenType one with PostScript outlines,
which GDI+ does not load: `GlyphFont` takes its outlines from GDI. Where the pointer is, `UserPointer` reads from Windows
in the overlay's process (the input hook answers only the game, so the bot's aim never shows here), every 15 ms, and only
where no other window covers the game; a frame is drawn again only when it came to or left something. Nothing moves the
pointer, and the window still lets every click through. Not as in the game: the hints for keys are left out; under the
rule stands where the item is, what its sockets hold and why it is kept (any registered `IItemNotes`: `Wishes` for what
the `IWishList` wants); a weapon's speed is its own number, not the game's word for it, which depends on who swings it.
The wish card is a row of small pictures to a goal, had on green and missing on red, its words in the tooltip. The skill
card has each skill's level with what items add (`Data.SkillLevels`: the game keeps only the points with the skill).

Later (the user's pointer): the game sets no Windows cursor while it has not the focus (read off it on 14 December 2026:
`GetCursorInfo` says none over the unfocused game, and the game's own gauntlet, a real Windows cursor, while it is
focused), and the bot plays unfocused: the user could not see where the mouse was. `PointerWindow` shows the gauntlet
there, only while Windows shows none (`PointerShow`), in a small click-through window of its own on a thread of its own,
told of each move by raw input. Not a real Windows cursor: only the game's own thread can set one over its window, which
would take more code in the game. The game draws nothing at the bot's aim, so the two are never mistaken, and no screenshot
has the pointer (they are the game's picture and the overlay's last frame).

Deferred live check: under `supervise.sh` with `--trail`, the overlay appears over the game and follows it (moved,
resized, minimized and restored: hidden while minimized; above the game only, under a window put over it; never
focused, clicks pass through); the panel at the top left names the quest (the activity's title as each starts, "starting"
before the first), the step in a player's words and the why, life and mana bars, level, class, area and act, gold,
Str/Dex/Vit/Ene with what gear adds in green, any unspent points and the four resistances; the skill card at the top
right with the trees' names; the act's quest strip along the top turning green as quests are done; the halo round her
with what she does above her head, red rings on the monsters near her (none in town; in the right place with the
inventory open); the gold rings of the walk and its X, the violet teleport lines; the last events at the bottom left
(a kill, a pick-up, a potion) with their ages; the trail's screenshots show the overlay laid over the game's picture
as before; and the Idle and Slow lines show no new stretch (the overlay's thread off the bot's flow).

## Stage 69: Cleanup

Delete `Bot` and its forwarders, `QuestRunner`, the migration seams, `PLAN.md` and the probes in
Program.cs. Switch `NoMutableStaticsTests` and `LayeringTests` to enforcing. Move the test project to net10.0
(the automation tests no longer need SampleBot). Fill `PublicAPI.Shipped.txt` as 0.1.0-preview.

*Verify:* SampleBot under 400 lines (394); CI green on Linux and Windows; a live Normal playthrough with its trail
(deferred, below).

*Done*, in two sittings of cleanup, then 27 steps. What each step moved, its departures and tests are in its own note
below; this is where it ended.
*What went.* `PLAN.md`, the probes (the `d2dotnet` tool's commands are the only diagnostics), the quest classes of the
SampleBot (`IQuest`, Quests.cs, QuestsAct2-5) and the static forwarders (`LevellingGuide`, `ItemRules`, `RuneUpgrades`,
`ClassCombat`, `Shop`, `StashPanel`, `InventoryPanel`); the 23 migration seams (`ILegacyActQuests` to `ILegacyWalk`, about
230 members) with their namespace; `TownChores`; `ClickTargets`, `SkillBinder`, the static log and clock; and `Bot`.
*Where it lives now* (D2Dotnet.Automation unless said):

| Was | Is |
|-----|----|
| `Bot`, the hand-wired composition root | `AddD2Automation` (the DI extensions, partial files by area): every role a `TryAdd` singleton of the game's provider, the interfaces aliases of the one instance |
| `Bot.Player()`, the heartbeat, the act's map and grid | `World.HeartbeatPlayer`, `Heartbeat` and its guards, `ActMapCache`, `WorldGrid`, `PlayerGrid`, `MonsterQueries`, `ThreatTracker`, `WaypointRegistry` |
| `Bot`'s walks and travel | `Movement` (`WalkMobility`, `DefaultMovement`, `TeleportPlanner`), `Navigation` (`Walker`, `Traveler`, `LevelExplorer`, `WalkState`) |
| `Bot`'s fights, the boss fights | `Combat` (`FightEngine`, `AreaClearer`, `BossFighter`, `SkillTableAttack`, `SkillMana`, `SkillKeyBinder`); an act's own in `Quests.ActN` |
| `Bot`'s upkeep, retreat, death and corpse | `Survival` (`FieldUpkeep`, `MercenaryTender`, `BeltRefiller`, `FieldMode`, `Retreat`, `DeathRecovery`, `CorpseRecovery`, `CorpsePickup`) |
| `Bot`'s inventory, pick-up, portals, new games | `Items.InventoryKeeper`, `Interaction.LootCollector`, `Town.TownPortalService`, `Session.GameSessionManager` |
| `TownChores`, the town tasks | `Activities.TownTasks` over `Items.GearWearer` and `InventoryPacker`, `Town.GearShopper`, `BeltStocker`, `TownSeller`, `TownVisitEnds`, `TownHealer` and the services of stages 37 to 39 |
| `QuestRunner` | `Goals.QuestRunner` (the run), `ActivityPreparation` (what comes before each try), over `Quests.QuestCatalog` and `Goals.CompleteDifficulty` |
| `QuestEquipment`, the anvil, Khalim's Will | `Items.QuestWeapons`, `Items.EquipmentService` |
| `CharacterBuild`, the point spending | `Build.CharacterBuild`, `Build.PointSpender` |
| `ClickTargets`, the aim, `SkillBinder`, the screenshots, the hook's counts | D2Dotnet.Automation.Windows: `UnitClicks`, `GameWindowAim`, `SkillSelection`, `GameScreenshots`, `StallDiagnostics` |
| `Bot.Log`/`Step`/`Why`, the trail, the panel's words, the watchers, `--record` | `Diagnostics`: `ActivityLog`, `ActivityReporter`, `ProofTrail`, `SpotDescriber`, `SceneDescriber`, the `GameWatcher`s, `Recording` |
| GoalHost.Run.cs's start | `GameAttachment` (Windows), `Session.GameEntrance` |
| The SampleBot | Program.cs, BotOptions.cs, GoalHost.cs, SampleBotServices.cs (section 9) |

*The role interfaces added, and why.* Each stands where a layer would otherwise call up, or where two services of one
layer need each other and a test must stand in for one. Read by the layers above and below alike: World's `IActMap`,
`IPlayerGrid`, `IWalkState`, `IWalkableGround`, `ILevelPresets`, `IHurtCheck` (the monster queries ask the attack whether she
can hurt one). Done by L3, asked by the steps: `Steps.Panels.INpcDialogOpener` (the NPC's menu needs her walked up to him).
Done by the Windows project, asked by the OS-neutral library: `Steps.IScreenAim`, `IUnitClicks`, `ITargetObserver`,
`ISkillSelection`, `IAimCalibration`, `IStallWatch`, `IGameEntryWindows`, `Diagnostics.IScreenshots`, `IScreenshotLayer` (the
overlay's). Between the actions: `Movement.IStraightWalk`; `Navigation.ITraveler`, `IWalker`, `ILevelExplorer`,
`IWaypointActivation`; `Combat.IMonsterFight`, `INearbyFight`, `IBossFight`; `Interaction.IObjectUse`, `IObjectReach`, `INpcTalk`,
`INearbyLoot`, `IPickupReach`, `IQuestLoot`, `INearbyObjects`, `ICinematics`; `Survival.IFieldUpkeep`, `IBeltRefill`, `ICorpsePickup`,
`IManaTopUp`, `IHopRest` (the walk asks for a rest, life and mana filled up where nothing is near, before a hop);
`Items.ICarriedItems`, `IRoomMaker`, `ICursorClearer`, `IWeaponSwap`, `IRewardAnvil`, `ICountessTargets`;
`Town.ITownHealer`, `ITownPortalHere`, `ITownVisits`, `ITransmuter`, `INpcMenu`, `IGoldRequests`, `IRepairBudget`,
`IMercenaryKindCheck` (the town asks the farming for gold without knowing it); `Session.INewGames`; `Build.IPointSpender`;
`Diagnostics.ISpotDescriber`, `Steps.Panels.IQuestLogProof`, `Quests.IQuestPanels`. In the activities and goals:
`Activities.ILevellingQuests` (the levelling asks which quests are done, the quests' catalogue answers), `IVisitedTown`, and
`Goals.IActivityPreparation`.
*The rules, enforced.* `LayeringTests` with no exception; `NoMutableStaticsTests` over every assembly, with two
exemptions, each with its reason in the test: a `[ThreadStatic]` field (one call's state on one thread, set and put back
around it) and the constant arrays of the map generator's line-for-line port of libd2 (`D2Dotnet.Maps.Engine`). It checks
the values too: a field declared as a read-only interface (`IReadOnlyDictionary`, `IReadOnlyList`, `IEnumerable`...) may
not hold a plain dictionary, list, set or array (step 27). Every other static table is frozen, immutable or wrapped read only; `SavedCharacters.Folder` is read only.
*The public API.* All of it is in `PublicAPI.Shipped.txt` as 0.1.0-preview: D2Dotnet.Automation 4468 entries, .Windows 162,
the DI extensions 50, the Overlay 270; the `PublicAPI.Unshipped.txt` files are empty (a new public member goes there).
Nothing has been published, so what 0.1.0-preview listed and no longer exists was taken out, not marked removed.
*The tests* are split by what they need, not only by OS: D2Dotnet.Automation.Tests (net10.0, also the Linux CI job),
D2Dotnet.Automation.Windows.Tests (net10.0-windows, without the SampleBot) and SampleBot.Tests (the SampleBot's own);
section 3.1 says what each holds. `GoldenServices` builds the same provider for the last two, each with its own roles (the
library's defaults, the SampleBot's choices).
*Departures from the plan, and why.* (1) The roles are singletons of the game's provider, one a process, as `Bot` held
them; only the class's profile is scoped to the game (section 7.3's scoping of the rest is a later behaviour change).
(2) The `Add...<T>` helpers of sections 3.1 and 4 are not built: nothing needed them, and their shape is better chosen with
the documentation's samples (stage 70). (3) Construction cycles are closed with `Lazy<T>` and `Func<T>`. (4) The watchers
are no hosted services, and the game's provider is not the host's (section 9). (5) The goal is a difficulty at a time.
(6) One switch was a `behaviour:` commit: the panel names the quests as the quest log does ("Den of Evil").
Deferred live check: under `supervise.sh` with `--trail`, a Normal playthrough from a new character to Nightmare: every
quest of each act (side quests included) done in the catalogue's order, town visits, deaths recovered, gold farming and
the Countess runs; the panel speaking as before; the Idle and Slow lines with no new stretch over 200 ms against stage
1's baseline; CI green on Linux and Windows. (The steps' own lines below name what to look at in it, part by part.)
*The 27 steps* (each a sitting: the solution compiling, its tests green, built and unit-tested first, every
step's live check deferred to one run at the end, as the user asked): 1. Foundations I (the log as a service,
`Lazy<T>`, the act map and the grid, the key bindings; `Bot` gets the provider); 2. Foundations II (aiming,
`ClickTargets` moved, panels closed, the game scope, skill mana and skill keys); 3. Foundations III (proof,
screenshots, the trail, the heartbeat and the describers); 4. Foundations IV (the inventory and the belt: Items,
Survival); 5. Foundations V (upkeep in the field and in town, the tables, the field mode); 6. retire
`ILegacyNpcDialog`, `ILegacySession` and `ILegacyAttack`; 7. `ILegacySurvival`, `ILegacyDeath` and `ILegacyRetreat`;
8. `ILegacyMovement`; 9. `ILegacyCombat` (with the World roles it needs); 10. `ILegacyFight` (the fight engine and its
tactics registered); 11. `ILegacyWalk`; 12. `ILegacyNavigation`; 13. `ILegacyInteraction` and `ILegacyTownPortal`;
14. `ILegacyTownServices` and `ILegacyMercenary`; 15. `ILegacyEquipment` and `ILegacyQuestSteps` (`QuestEquipment`
moved); 16. `ILegacyActQuests`; 17. `ILegacyFarming` and `ILegacyLevelling` (`CharacterBuild` into Build);
18. TownChores I (the town tasks into the library; the `Shop` and `StashPanel` forwarders gone); 19. TownChores II (the
chores' own work moved; `ILegacyTown` retired); 20. `ILegacyGoalRunner` and `ILegacyAgent` (`QuestRunner` into the
library; the Migration namespace gone); 21. `Bot` and the remaining statics deleted (the `GoalHost` composes the
library); 22. the SampleBot down to its composition root; 23. stage 69 closed (layering without the seam exception,
PublicAPI, the test projects, the docs); 24. every single-instance role registered by its interface, and a replaced role
reaching every consumer; 25. the comments and this text that still told the old state as the present;
26. the public API of the late `behaviour:` commits shipped, and this text true again; 27. the last two
plain static dictionaries frozen, and `NoMutableStaticsTests` reading values too.
*Conventions every step follows.* (a) A step moves a member verbatim, with its comments, into a public library type
of the right layer, leaves a one-line forwarder on `Bot` only while a seam or a SampleBot file still calls it, and
deletes the forwarder the moment its last caller moves. (b) From step 1 on, a role is registered in
`AddD2Automation` (or, if Windows-only, in D2Dotnet.Automation.Windows' `AddWindowsGameInput`, made at step 2) as
soon as it takes no seam and every dependency of it is registered; `Bot`'s lazy property then resolves it from the
provider. A role still taking a seam stays hand-built by `Bot` and may take resolved services; a registered role
never takes a hand-built one. Lifetimes stay what `Bot` gave them: singletons of the game's provider (one per
process, as `Bot` was), not game-scoped (making them scoped is a later behaviour change, not part of this plan).
(c) A construction cycle is closed with `Lazy<T>` (registered at step 1) or the existing `Func<T>` pattern
(`DeathRecovery`'s `() => Session`), never by a new seam. (d) A seam's consumers switch to the library's concrete
roles; a role interface is added only where a lower layer would call up (`LayeringTests`) or section 5 already
names one. (e) `PublicAPI.Unshipped.txt` gains every new public member and loses each retired seam's entries.
*Step 1, done.* D2Dotnet.Automation: `Diagnostics.ActivityLog` (`Bot.Log`'s body: the reporter's `Logged`, the
`LogWritten` event, the console line `[HH:mm:ss] message` byte for byte, through an injected `TextWriter`) and
`Diagnostics.ActivityLoggerProvider` (`BotLogger<T>.Log`'s rule: Information and up, an exception's message
appended, written through the `ActivityLog`); `World.ActMapCache` (`Bot.Act` and `_act` verbatim, `KnownAct`, a
`Generated` event, `Use` for an act generated elsewhere, and the level queries `PresetMonster`, `NpcPresets`,
`PresetPositions`, `LevelPlaces`, `RouteLength`, `HasRouteToTown`); `World.WorldGrid` (`GridHere`, `KnownGrid`, the
live collision read at most every 500 ms with each differing room logged once, `StallFlags`, `NearestWalkable`);
`Steps.KeyBindingsCache` (`Keys`, `Refresh`). The DI extensions: an internal `LazyService<T>` registered as
`Lazy<>`, the `ActivityLog` (the console's), `AddLogging` with the `ActivityLoggerProvider`, `ActMapCache`,
`WorldGrid` and `KeyBindingsCache` (TryAdd; the ones over the game's reader by factory, so a provider without a game
still builds). `Bot` takes the provider (its last constructor parameter; the `MapGenerator` parameter went), and
`Act`, `GridHere`, `Keys`, `RefreshKeys`, `PresetMonster` and the quests' seam bodies forward to the resolved roles;
`Bot.Log` (static, called from every town and quest file) forwards to `BotDiagnostics.Log`, the `ActivityLog`
instance the `GoalHost` registers, so the provider's log and the static one are one. The composition subscribes
`Bot.ActGenerated` (what the `Act` getter did on a generation: `Items.Difficulty`, `Items.IsRunewordBase`) to
`ActMapCache.Generated`. The character selection's starter is the library's `GameEntry`, made in `GoalHost.Run.cs`,
not a `Bot`. Departures, and why: the level she stands in (`Player().Area`, read through the heartbeat) and the act's
town are the caller's, passed in, since L1 reads only the reader, data and maps (so `Act[Player().Area]` now reads
the player before the map context: only the exception that stops a run outside a game can differ); `WorldGrid`'s
time is the registered `TimeProvider` (the system's, as `DateTime.UtcNow` was) and its line goes through `ILogger`
in the same words; the starter's failure screenshots are taken at once, named and logged as `Bot.Screenshot` named
them (no play waits on them). Tests: `GoldenServices` builds each golden `TestBot`'s provider (`AddD2Automation`
over the replayed reader, the recording input, the hidden window, the install's data and maps, the bot's log), and
the act is set with `ActMapCache.Use` instead of reflecting into `_act`; `WorldMapTests` (an act generated only on a
new act, seed or difficulty; one taken in not generated again; the live collision every 500 ms at most, each room
logged once) and `FoundationServicesTests` (`Lazy<T>` resolves once; the log's line, event and time; the library's
loggers from Information up).
Deferred live check (step 1): the log lines and the overlay's last events as before (the console's
`[HH:mm:ss] message` lines unchanged, the Idle and Slow tooling reading them); a new act or game generates its map
once (no repeated generation stalls in the Idle and Slow lines); the "The game's collision differs from the map"
lines as before, once a room; the character selection entered from a stopped run (the starter's `GameEntry`).
*Step 2, done.* D2Dotnet.Automation: `Steps.IScreenAim` (`Aim`, `ToScreen`, `AimHeightFor`), `Steps.IUnitClicks`
(`ClickAsync(UnitRef, onScreen)`, `InteractAsync(UnitRef, right, aim)`) and `Steps.ITargetObserver` (`Targeted`, what
`RecordedGameInput` did for `--record`, which now implements it); `Steps.Panels.PanelCloser` (`Bot.ClosePanels`
verbatim: up to three Escapes while a panel is open, 250 ms after each, the wait still named "ClosePanels"), registered
in `AddD2Automation`; `Combat.SkillMana` (`CanCast` with the mobility mana reserve, `ManaCostOf`) and
`Combat.SkillKeyBinder` (`BindAsync`, `KeyFailedAsync` with its 10 s throttle, and the `SkillKeysOnEntry` handler: it
is itself the `IGameLifecycleHandler` of order 100). D2Dotnet.Automation.Windows: `GameWindowAim` (`Bot.Aim`'s
halfway retry, `AimHeightFor` with `_aimHeights`, `_aimMisses` and `AimHeights`, `Calibrate`, and the seam's rule: the
window's `AimHeight` when the targeter is the memory one, else the probe) and `UnitClicks` (`ClickTargets` verbatim,
`Bot.NewScreenSearch` its own search, made only for a click asked for on the screen beside the hook);
`AddWindowsGameInput` replaces `AddUnitTargeting` (its registrations, plus `UnitClicks` and `GameWindowAim`), and
`GoalHost.Run.cs` calls it. The DI extensions: `CurrentGame` (`_gameScope`, `OpenGameScope` with its "Playing X as a
Y" line, `GameScope`, `Profile` with the provider fallback, and `ProfileOf(player)` for the callers that pass her as
they read her) and `GameScopeOnEntry` (order -100). `src/SampleBot/ClickTargets.cs` is deleted; `Bot.Clicks`,
`Targeter` and `ScreenAim` resolve the registered `IUnitClicks`, `IUnitTargeter` and `GameWindowAim`, `PanelCloser`
the registered one, and `Aim`, `AimHeightFor`, `Calibrate`, `ClosePanels`, `CanCast`, `ManaCostOf`,
`BindSkillKeysAsync`, `SkillKeyFailedAsync`, `Profile`, `GameScope` and `OpenGameScope` forward. The log lines go
through `ILogger` in the same words ("X is hovered N pixels above its feet.", "Screen mapping checked on ...", "Warning:
the cursor hovered none of ...", "X's key did not select it: ... bound anew.", "Playing ... as a ..."; SYSLIB1012 is
suppressed on the "Warning:" one to keep its words). Departures, and why: (1) `CurrentGame`, `SkillMana` and
`SkillKeyBinder` are hand-built by `Bot`, not registered: they read her through the bot's heartbeat (`Player`), its
mobilities and movement and its hotkeys, all still the bot's (convention (b)); their late-built inputs are `Func`s
(convention (c)). (2) `SkillMana` takes whose profile to read as a `Func<MainPlayer, CharacterProfile>`
(`CurrentGame.ProfileOf`), not `ICharacterProfileProvider`: `Bot.CanCast` read the game scope's profile first, which can
differ from the provider's (a phase variant asked anew at each level), so the reads stay as they were; the roles
already in the library still ask the provider. (3) `UnitClicks` takes the hover read as a `Func<HoveredUnit?>` (as
`ScreenSearchTargeter` does), not the reader, so it is tested without a game. (4) The aim's rule checks the targeter's
type rather than reading `Hover`, so the hover's writer is no longer made by an aim-height ask, only by the first hold
or click (it writes nothing until then either way). (5) `SkillKeyBinder`'s throttle reads the `TimeProvider` (the
system's in the bot, as `DateTime.UtcNow` was). (6) `AddUnitTargeting` (shipped in 0.1.0-preview) is marked removed in
PublicAPI.Unshipped.txt. Tests: `GoldenServices` registers the bot's clock and generation, `BotStores.Clicks` and
`AddWindowsGameInput` without a hook (her position read through the test's bot), as the GoalHost does;
`AimHeightTests` asks `GameWindowAim`; `NoHookLeakTests` uses `AddWindowsGameInput` and checks that `GameWindowAim` and
`UnitClicks` take no hook or writer; `UnitTargetingTests` checks that `UnitClicks` clicks through memory with the hook
(no peek, the recording input told of the unit), searches the screen beside the hook only when asked (the corpse's
fifth try) and without the hook always, refusing a click through memory there; `SkillKeyBinderTests` (the 10 s
throttle and its line, the skills bound on entry, order 100). Seen: `DecisionGoldenTests.Teleport_decisions` fails now
and then in a full SampleBot.Tests run (one Black Marsh line's next hop differs) and passes alone; it does so at step
1's commit too (one of two full runs there), so it predates this step (an order-dependent grid, not looked into here).
Deferred live check (step 2): NPCs, warps, doors, chests and her corpse are clicked through memory as before (no
screen search with the hook in, except the corpse's fifth try: "Corpse: try 5, ..., searched for on the screen");
`--record` still writes a "Target" entry before each click through memory; Calibrate's "Screen mapping checked on ..."
line at the start; a new game rebinds her skill keys once ("bound anew" lines only on a key that selected nothing, at
most every 10 s, as before); the "Playing ... as a ..." line at each game; the panels closed with Escape before a walk
as before; no new Idle or Slow stretch.
*Step 3, done.* D2Dotnet.Automation: `Diagnostics.IScreenshots` (`Folder`, `Screenshot`, `Save`, `KeepWithinBudget`,
`Flush`) and `Diagnostics.IScreenshotLayer` (`ScreenshotLayer`: what is laid over a picture), which D2Dotnet.Overlay's
`OverlayImageStore` implements (`AddOverlay` registers it as the layer); `Diagnostics.ProofTrail` (moved from the
SampleBot, taking the screenshots and the `AreaArrivalGuard` rather than the bot; with it `Bot.Proof`, `Failure` and
`TrailFolder` as `Proof`, `Failure` and `Folder`); `Diagnostics.SpotDescriber` (`Bot.Describe` verbatim, over the
reader and the `ActMapCache`: the panel's "walking to Akara" word for word) and `Diagnostics.SceneDescriber`
(`Bot.Surroundings` verbatim, over the reader and `MonsterQueries`); `Steps.Panels.QuestLogProof`
(`Bot.ProofQuestLog`: the panels closed, the quest log key, 700 ms, the picture, the panels closed; a step, since
Diagnostics may use only L1); `AreaArrivalGuard.NoteFirstMove` (`Bot.NoteFirstMove`, its line through an `ILogger` the
new constructor takes). D2Dotnet.Automation.Windows: `GameScreenshots` (`Bot.Screenshot`, `Save` with its capture and
saving locks, the detached save chain and the overlay's frame laid over, `ScreenshotFolder` as `FolderIn`,
`ScreenshotBudget` as `DefaultBudget` (1 GB; `Budget` settable), `KeepWithinBudget`, `FlushScreenshots` as `Flush`;
the capture a `Func<Screenshot>`, `Of(window, ...)` the game window's), `EndKey` (the `IStopKey` over
`Interop.IsKeyDown(VkEnd)`) and `StallDiagnostics` (`Bot.StallInput` and `ILegacyMovement.WatchInput`'s snapshot of the
hook's counts, `Watch()`); `AddWindowsGameInput` registers the three (`IStopKey` with TryAdd, the pictures in the
`DataFolder`'s screenshots folder with the registered layer). The DI extensions: `BotHeartbeat`'s assembly in
`AddD2Automation`, in its order: `CachedGameState` (`IGameState`), `StuckWatchdogOptions` (five minutes:
`Bot.StuckLimit`), `DeathGuard`, `AreaArrivalGuard`, `StuckWatchdog`, `StopKeyGuard`, the `Heartbeat` (`IHeartbeat`)
over the guards as one ordered list (End, death, arrival, stuck), its factory then making the `ProofTrail` and
subscribing `CharacterStuck` to its `Failure` (when pictures are registered), and the `WaitHeartbeat`; with them
`ProofTrail`, `QuestLogProof` and `SpotDescriber`. SampleBot: `BotHeartbeat` is the bot's view of the resolved
instances (`Bot.Heart`, made on first use as before; `Bot.Player()` still invalidates the state and beats, on them);
the GoalHost's own `IGameState`/`IHeartbeat` registrations went; `Bot` keeps forwarders (`Heart`, `Screenshot`,
`Proof`, `Failure`, `ProofQuestLog`, `Describe`, `Surroundings`) and resolves `Screenshots`, `QuestLog`, `Stalls` and
`Spots` (`Scenes` hand-built: `MonsterQueries` takes the combat seam); `TrailFolder`, `StartTrail`, `FlushScreenshots`,
`KeepWithinBudget`, `ScreenshotBudget`, `ScreenshotFolder`, `Save`, `StallInput`, `NoteFirstMove` and `StuckLimit`
were deleted, their callers on the library's members; `Timed` was unused and deleted. Every line goes through `ILogger`
in the same words (numbers formatted as before, in the current culture). Departures, and why: (1) the heartbeat's
events are the provider's `IAutomationEvents` rather than a bus of each bot's own: in the GoalHost that is the log's
bus, where only `LogWritten` and `ActivityStarted` had subscribers (the overlay's), so nothing new reacts; the bots of
the title screen and the character selection, whose events the own bus kept apart, are gone since step 1. (2) The
golden providers register a bus of their own (no longer `BotDiagnostics.Events`), so the bots of parallel tests do not
see each other's guards' events. (3) `GameScreenshots` has no constructor over the window (two public constructors
with optional parameters break RS0026): `GameScreenshots.Of(window, folder, layer, logger)`. Tests: `ScreenshotTests`
(the overlay's layer over a saved JPEG, none without one, a failed capture saving nothing, the folder kept within its
budget the oldest first and the emptied trail folders deleted, the folder in the data folder; the trail: nothing
before its start and a failure as a plain screenshot, the old runs pruned, the pictures numbered in order and named
after the moment); `HeartbeatTests` (the heartbeat `AddD2Automation` registers: the guards' order and instances, the
five minutes, End; the stuck stop logged with a picture; the first move in an area logged once);
`PlayerHeartbeatGoldenTests` read the trail's folder through `Heart.Trail`; `GoldenServices` as above.
Deferred live check (step 3): `--trail` writes a JPEG every 3 s and one at each key moment (an arrival's "arrived in
X", a quest's, a boss's, a death's "died") into its run folder, with the overlay laid over each; trails older than two
days are pruned at the start and the screenshots stay within 1 GB; `--quest-log` and a quest's done picture show the
quest log; End stops her (at once, also in a long wait); a death, an arrival ("Moving (walking) N s after arriving in
X" once an area) and a stuck stretch (logged with its picture) are seen as before; a stalled walk's line names the
hook's counts and the window as before; the panel names where she walks as before ("walking to Akara", "a spot near
the Waypoint", "on through the Black Marsh"); "Round her at her death" and "Big blow" lines as before.
*Step 4, done.* D2Dotnet.Automation: `Items.InventoryKeeper` (`Bot.Loot`'s `ClearCursorAsync`, `SwapPlace`,
`MakeRoomForAsync` with its cost table, `LowestDurability` and `HasItem`, and `Bot.Portals`' `KeysCarried` and
`TownPortals`, verbatim: the same clicks, the 300 and 400 ms waits, the 2 s deadline, the same lines through `ILogger`)
over the reader, the data, the input, the clock, the library's `InventoryPanel`, the panels' clicks, her (`Func`), the
aim (`IScreenAim`), the pick-up (`Lazy<LootCollector>`, for `Ignore`: the pick-up makes room through the keeper) and
the `SellPolicy`; `Survival.BeltRefiller` (the SampleBot's `InventoryPanel.RefillBeltAsync`, which still takes the
panels' clicks to use, the town chores passing their own, and `Bot.Survival`'s `RefillBeltWhenQuietAsync` with
`_lastRefill`: every 8 s at most, a row's room or no healing potion in the belt, no monster within 12 or 25) over the
restock plan (`BeltLayout`, `Surplus`: what `Shop.BeltLayout` and `Shop.Surplus` forwarded to), `MonsterQueries` and
the failure picture. SampleBot: the static `InventoryPanel` (TownChores.cs) is deleted, its callers (TownChores.cs,
TownTasks.cs, Quests.cs, QuestEquipment.cs, `Bot.Quests`) on `Bot.InventoryUi`, the library's static `FreePlace` and
`Bot.BeltRefiller`; `Bot.InventoryKeeper` and `Bot.BeltRefiller` are hand-built (convention (b): the pick-up, the sell
policy, the restock plan and the monster queries are still the bot's); `ClearCursorAsync`, `MakeRoomForAsync`,
`HasItem` and `LowestDurability` stay as forwarders (the seams and the town files call them), `SwapPlace`,
`RefillBeltWhenQuietAsync`, `KeysCarried` and `TownPortals` went (the seams' bodies ask the keeper and the refiller).
Departures, and why: (1) neither role is registered in `AddD2Automation`: each takes a role `Bot` still builds by hand
(`LootCollector`, `SellPolicy`, `ProfileRestockPlan`, `MonsterQueries` take seams), so they are registered with those.
(2) The deadlines and `_lastRefill` read the clock's time (the system's in the bot, as `DateTime.UtcNow` was). (3)
`BeltRefiller` takes the failure picture as an `Action<string>` (`Bot.Failure`, as `GameUi` takes it), since the
`ProofTrail` is made only when pictures are registered. (4) `RefillBeltWhenQuietAsync`'s summary said "every 20 s at
most"; it says 8 s now, as the code does. Tests: `MakeRoomFor_decisions` asks `Bot.InventoryKeeper`,
`SwapPlace_decisions` the keeper's public `SwapPlace` (no reflection), `Inventory_grid` the library's
`InventoryPanel.FreePlace`, `Shop_belt_layout` the bot's `RestockPlan`; the four golden files unchanged. The
PanelsTests line comparing the static forwarders with the library went with them.
Deferred live check (step 4): a full inventory makes room as before ("Dropped X to make room for a WxH item.", the
cheapest place first; quest items, treasures, tomes and the cube never dropped; kept items only for a quest item); a
held item is put back ("Holding X: putting it back."), swapped in for one droppable item ("No room for X: swapped it in
for Y.") or dropped; the belt refills on the way when quiet (no monster within 25, or 12 with no healing potion in the
belt; at most every 8 s; "Moved N potions from the inventory to the belt.") and in town (the RefillBelt task and the
potions' top-up), a column of a kind beyond the layout drunk as before; repairs, keys and town portal scrolls bought as
before (the durability, the keys and the scrolls counted by the keeper).
*Step 5, done.* D2Dotnet.Automation: `Survival.FieldUpkeep` (`Bot.Survival`'s `DrinkIfNeededAsync` with its `Where`
labels, the repair, the mercenary and her potions; `TopUpManaAsync`; `LeaveBelowLife` and `LeaveBelow`) over the
reporter, the repairs trip (`TownTripCheck`), `Survival.MercenaryTender` (`TendMercenary` and its five fields, the
feeding pause of two minutes when his life reads stuck after a potion), the monster queries, the survival check, the
potion drinker, the fight near her (`Func<AreaClearer>`: it reaches back through the fight) and the act's map;
`Town.TownHealer` (`HealInTownAsync`, the healer `TownNpcs.Of(town).Healer`, talked to through the `NpcInteractor`);
`Survival.CorpsePickup` (`PickUpCorpseAsync`: seven tries, the walk a few steps off, the plain step off, the click
through memory and the screen search on the fifth try) over `Steps.ISkillSelection`; `Survival.SurvivalContextReader`
(`ILegacySurvival.ReadSurvival`'s body; the seam forwards to it until step 7); `Survival.FieldMode` (`NoPotions`, set
where `Bot.NoPotions` and `ILegacyFarming.FarmingMode` set it, and `Farming`, which the `FundsRequests` set as their own
`Farming` changes, through their new `FieldMode` property); `RepairService.RepairsAffordable` (`Bot.RepairsAffordable`,
the farming read on the `FieldMode`, its rule the static `Affordable`); `GameSessionManager.ExitAndRetryAsync`
(`Bot.ExitAndRetryAsync`: the line, the picture, the panels closed, the new game, healed in town through
`Lazy<TownHealer>`). D2Dotnet.Automation.Windows: `SkillSelection` (`SkillBinder`'s `Open` as `OpenRight`, `FindIcons`,
which diffs two pictures of the window, and `MakeLeftAttack`), registered by `AddWindowsGameInput` as
`ISkillSelection`, her read through the heartbeat as `Bot.Player()` reads her (the beat's player, the one its guards checked; review fix: it first returned the state's, read again after the beat). The DI extensions register `FieldMode`.
The tables: `Bot.Tables.cs` is deleted. `NpcTowns` and `Healers` were forwarders to `TownNpcs` (the `NpcInteractor`
reads `TownNpcs.NpcTown` since stage 9, the `TownHealer` `TownNpcs.Of`); `BossLairs` and `HitAndRun` are
`RetreatOptions`' default `HitAndRunAreas` and `ActBosses` `ArrivalOptions`' default `AmbushBosses`, checked equal as
sets before the switch (the old tables kept verbatim in `RetreatTests` and `TownPortalTests`), so the switch is no
behaviour change; `Bot` passes the defaults only when no options are injected (the `GoalHost` injects the registered
defaults), and the boss tactic takes a frozen copy of the retreat's hit-and-run levels; `DangerousCurses` was unused.
`src/SampleBot/SkillBinder.cs` is deleted. `Bot` keeps forwarders for `DrinkIfNeededAsync`, `LeaveBelow`,
`HealInTownAsync`, `PickUpCorpseAsync` and `NoPotions` (seams and the town and quest files call them); `TopUpManaAsync`,
`ExitAndRetryAsync` and `RepairsAffordable` went, their seams' bodies on the library's members. Departures, and why: (1)
`TendMercenary` with its fields is `FieldUpkeep`'s own part, `MercenaryTender`, so the mercenary's potions are tested
without the survival check's and the repairs' dependencies; its times read the clock's time (the system's in the bot,
as `DateTime.UtcNow` was), so the test moves time on; `TopUpManaAsync` keeps `DateTime.UtcNow`, as it compares with the
drinker's times the survival check stamps with it. (2) `SkillSelection`'s 2 s deadlines read the clock's time too;
`FindIcons` returns a read-only list. (3) None of the new Automation roles is registered but `FieldMode` and the
Windows `SkillSelection`: each takes a role `Bot` still builds by hand (the `Walker` and `WalkMobility`, the
`TownTripCheck`, the `NpcInteractor`, the `Retreat`, the `TownPortalService`, `MonsterQueries`, the restock plan), so they
are registered with those (convention (b)); `TownHealer` stays hand-built until step 12, as planned. (4) The
`GameSessionManager` takes the trail's picture as an `Action<string>` (`Bot.Proof`), since the `ProofTrail` is made only
when pictures are registered. (5) `FundsRequests` takes the `FieldMode` as an init property, not a constructor
parameter: its constructor shipped in 0.1.0-preview. Tests: `SurvivalSwitchGoldenTests` runs the check through
`bot.Upkeep` (the `Survival.txt` golden unchanged); `MercenaryTenderTests` (a potion that does not raise his life pauses
his potions for two minutes, and they come again after; one that does is followed by the next after 2.5 s; a reading
never seen at half or more gets none); `TownServicesTests` (the repairs' affordability rule, and the `FieldMode`'s
farming following the funds requests); `CorpseAndDeathTests` builds the `GameSessionManager` with its new parts;
`TownNpcsTests` and `DistanceAndTownTests` compare with `TownNpcs`, the bot's forwarding tables gone.
Deferred live check (step 5): potions drunk as before (the survival check's lines, "Mana N%: a mana potion ... for what
comes" before Mephisto's moat and Diablo's seals); the mercenary fed below half his life ("The mercenary's life is N%:
gave him a ..."), not her last two healing potions above a quarter, and the two-minute pause when his life reads stuck
("... still reads N% after a potion: no more potions for him for two minutes."); his death logged with its picture; the
healer visited below 90% ("Talked to Akara: life N%, mana N%."); her corpse picked up after a death ("Corpse: try 1,
..."; Attack made the left skill first when it is not: "The left skill is X: N icons in its selection ..."; the fifth
try "searched for on the screen"); a leave-and-retry ("... Leaving the game to try again.") heals in town in the new
game; gold farming drinks and buys no potion, and after a failed repair no repairs trip until the round ends in town;
the hit-and-run levels (portal first at Duriel, the Council, Mephisto, Diablo, Baal) and the ambush on the way back as
before; no new Idle or Slow stretch.
*Step 6, done.* `ILegacyNpcDialog`, `ILegacySession` and `ILegacyAttack` are retired: the three files, their
PublicAPI.Unshipped entries and `Bot`'s explicit implementations are deleted. D2Dotnet.Automation:
`Steps.Panels.INpcDialogOpener` (`OpenDialogAsync`, `CloseDialogAsync`), a role of L2 kept after stage 69 (the NPC menu
may not call up into L3), which `Interaction.NpcInteractor` implements (its open through an explicit member, as its own
`OpenDialogAsync` takes the speech's flag, passed as before: not given). `Steps.Panels.NpcDialog` takes the opener and
`IScreenAim` (`Bot.Aim` forwarded to the `GameWindowAim`); `Session.GameSessionManager` takes the opener (the close
before Save and Exit). `Combat.SkillTableAttack` takes `IScreenAim` (the aim and `AimHeightFor`), `IUnitTargeter` (the
hover held for a burst: `Hold(new UnitRef(Monster, id, position))`, a helper `SkillTableAttack.Hold`), `SkillMana`
(`ManaCostOf`) and `SkillKeyBinder` (`KeyFailedAsync`); `SorceressMeteorTactics` the aim and the key binder;
`SkillCast` and `MeleeSwing` the aim, the targeter and the key binder; the same calls in the same order. `Bot.Hover`
(the memory targeter's override) went with the seam, its last caller. Departures, and why: (1) the opener is taken as
`Lazy<INpcDialogOpener>` by both: the `NpcInteractor` travels, the `Traveler`'s last leg (`NewGameLeg`) is the
`GameSessionManager`, which closes a dialog through the opener (convention (c)); `Bot` passes `new Lazy<...>(() =>
Npcs)`. (2) The `GameSessionManager` takes no `IScreenshots`: the seam's `Screenshot` was no longer called there (its
pictures are the trail's, the `proof` it takes). (3) The hover held without the hook is the `ScreenSearchTargeter`'s
`NothingHeld` rather than null: nothing held either way. (4) None of the roles is registered (convention (b)): the
`NpcDialog`'s opener (the `NpcInteractor`, which takes `ILegacyMovement`, `ILegacyNavigation` and `ILegacyInteraction`)
and its player (the bot's heartbeat read) are hand-built, `SkillCast` takes the `SkillKeyBinder` (hand-built: the game
scope's profile and the bot's movement), `MeleeSwing` takes `ILegacyCombat`, the attack and the Meteor `ILegacyCombat`
and `ILegacyFight`; each is registered with the last of those. Tests: the seams' fakes are fakes of the new
collaborators, `FakeAim`, `FakeTargeter` and `KeyFailures` with the real `SkillKeyBinder` and `SkillMana` over no game
(`AttackFakes.cs`, linked into SampleBot.Tests): `FightEngineTests`' attack, `NewRolesTests`' cast (a failed key is a
bind and its line), `WindDruidProfileTests`' Hurricane; `FightTacticsGoldenTests`' traps cast through the bot's real
`GameWindowAim`, targeter and key binder; `CorpseAndDeathTests`' new-game path through a `NoDialogs` opener;
`PanelsIITests` checks the `NpcInteractor` is the opener and `Bot` no longer is. The solution compiles; the
D2Dotnet.Automation.Tests (all), the SampleBot.Tests of the panels, combat, session, steps, golden and architecture
areas and `NoRealInputTests` pass (`DecisionGoldenTests.Teleport_decisions` failed once in the batch and passes alone,
as seen since step 1).
Deferred live check (step 6): NPC menus open and close as before (Trade at Akara, Charsi and the other vendors, the
heal at the healer, Cain's identify, Warriv's "Go East" by the keys and, failing them, the learned height's clicks: no
new "Could not pick option" line); Save and Exit closes an open dialog first; the attacks aim and hold the hovered
monster as before (casts go at the target by its id with the hook in, the bursts, the Meteor at a pack, a melee build's
swings, the buffs, curses and summons through `SkillCast`); a skill key that selects nothing rebinds once ("X's key did
not select it: ... bound anew.", at most every 10 s); the cheapest skill at a weak monster (Fire Bolt) as before; no new Idle or
Slow stretch.
*Step 7, done.* `ILegacySurvival`, `ILegacyDeath` and `ILegacyRetreat` are retired: the three files, their
PublicAPI.Unshipped entries, `Bot`'s explicit implementations and `Bot.Surroundings` (the `SceneDescriber`'s forwarder,
its last callers the seams) are deleted. `Survival.SurvivalCheck` takes the `SurvivalContextReader` (was `ReadSurvival`),
her as the heartbeat reads her (`Func<MainPlayer>`, `Bot.Player`), `MonsterQueries` (`Enemies`), the `SceneDescriber`
and the `ProofTrail` (a big blow's picture). `Survival.CorpseRecovery` takes the pickup (`Lazy<ICorpsePickup>`: the
`CorpsePickup` takes the recovery) and the `ProofTrail` (a gear lost); `Survival.CorpsePickupHandler` the town through
`Lazy<ITraveler>`; `Survival.DeathRecovery` her, the town (`Lazy<ITraveler>`), the healer (`Lazy<ITownHealer>`), the
`SceneDescriber`, `IScreenshots` (a death's picture) and the `ProofTrail`; `Survival.Retreat` her, the portal home
(`Lazy<ITownPortalTrips>`, the `TownPortalService`: it takes the retreat), the town, the way on foot and the walk
(`Lazy<ITraveler>`) and the healer (`Lazy<ITownHealer>`, below 90%); the same calls in the same order.
`VitalsHistory` is registered by `AddD2Automation` (`Bot.Vitals` resolves it). Departures, and why: (1) three small
roles, against convention (d): `Navigation.ITraveler` (`Town`, `HasRouteToTown`, `TravelToAsync`; the `Traveler`
implements it, its `HasRouteToTown` the act map's `HasRouteToTown(from, Town)` over the act the traveller reads, the
bot's act map's), `Town.ITownHealer` (`HealInTownAsync`; the `TownHealer`) and `Survival.ICorpsePickup`
(`PickUpCorpseAsync`; the `CorpsePickup`). The concrete roles take seams or hand-built roles (the `Traveler`
`ILegacyMovement` and `ILegacyNavigation`, the `TownHealer` the `NpcInteractor`, the `CorpsePickup` the walker), so
the death's, the corpse's and the retreat's tests could fake them only through those seams, which go at later steps;
the roles keep the tests on what the survival asks and outlive the seams. (2) The route home is the traveller's, not
the `ActMapCache`'s as planned: the `ActMapCache` reads the game's map context and the levels table, which the
retreat's tests have not (they run without the game's files); the answer is the same act's. (3) The town is the
traveller's (`Bot.Town` was), not a new `World` read. (4) Only `VitalsHistory` is registered (convention (b)): the
`PotionDrinker` takes the hand-built `InventoryPanel` and `GameUi`, the `SurvivalCheck` the hand-built
`SurvivalContextReader` (the retreat, the town portals, the monster queries over `ILegacyCombat`), the corpse's and
the death's roles the hand-built pickup, traveller and healer, the `Retreat` the traveller and the portal service;
each is registered with the last of those. Tests: `SessionFakes`' `RecordedDeath` is a fake of the new collaborators
(`ICorpsePickup`, `ITownHealer`, `ITraveler`, `IScreenshots`, with a real `ProofTrail` over it: a failure is logged and
pictured, so `CorpseAndDeathTests`' failure is its picture) and `FakeGame.Scenes()` the real `SceneDescriber` over the
test game; `RetreatTests`' `Legacy` and `TownPortalTests`' `NoRetreat` fake the portal trips, the traveller and the
healer; `FoundationServicesTests` checks `VitalsHistory` is one a provider. The solution compiles; the
D2Dotnet.Automation.Tests (all), the SampleBot.Tests of the session, survival, town portal, death, corpse, retreat,
architecture and golden areas and `NoRealInputTests` pass.
Deferred live check (step 7): low life retreats as before ("... Leaving for town.", then "Back in town through a town
portal." or, without one, "... Running back to town." on foot, then the healer); with no portal and no way on foot
(Tal Rasha's tomb, the Arcane Sanctuary) out of the game; a second retreat from the same level within three minutes
avoids it for ten ("X: retreating from it twice in a row; avoiding it for ten minutes."), never a town or a hit-and-run
level, whose town visit is a quick one; a big blow logs its surroundings and its picture; the wait for mana with no
monster near; a death recovered ("Died in X. Pressing Esc...", its picture and "Round her at her death: ...", the new
game, the corpse picked up, "The corpse is picked up: all her gear is back (N items).", healed below 100%); her corpse
in town picked up before leaving a game and after entering one; a corpse marked at the start brought back by a new
game; no new Idle or Slow stretch.
*Step 8, done.* `ILegacyMovement` is retired: the file, its PublicAPI.Unshipped entries, `Bot`'s implementation (in
Bot.Teleport.cs), `Bot.SkillKeyFailedAsync`, `Bot.TeleportToAsync` and `Bot.TimedTeleportAsync` (left without a caller)
are deleted, and the `TeleportOptions` parameter of `Bot`'s constructor with them (the planner is resolved). Its 22
consumers take the library's roles: her through `World.HeartbeatPlayer` (new: `Bot.Player()`'s read moved verbatim,
the state invalidated, a beat, the beat's player; `Bot.Player()` forwards to it), `CanCast` the `SkillMana`, the
skill key's failure the `SkillKeyBinder` (`KeyFailedAsync`), `Aim` and `ToScreen` the `IScreenAim`, the first move
the `AreaArrivalGuard`, the drink the `FieldUpkeep`, `Enemies` the `MonsterQueries`, the hit while walking and the
walk the `Walker` (the walk mobility through `Lazy<Walker>`), the stall's input watch the `StallDiagnostics` behind
the Steps' new `IStallWatch`, `ClosePanels` the `PanelCloser`; the same calls in the same order. Registered by
`AddD2Automation`: the `HeartbeatPlayer`, `IPlayerGrid` and the `TeleportPlanner` (`Bot.TeleportPaths` resolves it);
by `AddWindowsGameInput`: `IStallWatch` and `IClientArea` (the `GameWindow`). Departures, and why: (1) two small roles,
against convention (d), as at step 7: `World.IPlayerGrid` (`GridHere`, `StallFlags`; the `PlayerGrid` over the
`WorldGrid` and the `HeartbeatPlayer`), because the `WorldGrid` needs the game's levels table and map generator, which
the movement's, the navigation's and the interaction's tests have not; and `Survival.IFieldUpkeep`
(`DrinkIfNeededAsync`; the `FieldUpkeep`), because the `FieldUpkeep`'s graph (the potions, the retreat, the town trips)
is far beyond what a walk's test should build. (2) The mobilities and `DefaultMovement` are not registered, against the
plan: they take hand-built roles (the `SkillMana` and the `SkillKeyBinder` over the bot's mobilities and keys, the
`FieldUpkeep`, the `MonsterQueries` over `ILegacyCombat`, the `Walker` over `ILegacyWalk`), and convention (b) keeps a
registered role from taking a hand-built one; `Bot` builds them as before, the list in its order (Teleporting,
BladeWarping, Leaping, Walking). They are registered with the last of those seams. (3) The walk mobility takes the
upkeep through `Lazy<IFieldUpkeep>` as well as the walker through `Lazy<Walker>`: the upkeep's town trips take the town
portal, which takes the movement, which takes the walk mobility (convention (c)). Tests: `MovementTests`' `Legacy`
became the shared `Movement/MoveWorld` (the library's `HeartbeatPlayer`, `SkillMana` over a few skills' costs,
`SkillKeyBinder`, `AreaArrivalGuard`, `MonsterQueries` and `PanelCloser` over the test's her, with fakes of the aim, the
grid, the upkeep and the stall watch noting their calls), `InteractionTests`' `Standing` is a `MoveWorld` with her mode
set, and the navigation's, the doors' and the fight's tests build their roles over it; a key's failure is the
binder's bind and a hit on the way the walker's; `DecisionGoldenTests.Teleport_decisions` resolves the
`TeleportPlanner` from the bot's provider (`TestBot.Services`). The solution compiles; the D2Dotnet.Automation.Tests
(all), the SampleBot.Tests (all but the repository-root ones outside the repository, which pass built inside it, and a
heartbeat timing test that passes alone), the architecture and golden tests and `NoRealInputTests` pass.
Deferred live check (step 8): walking and teleporting as before (a Sorceress: "Moving (teleporting) ..." and
"Moving (walking) ..." once after each arrival, the hops at a target, the walk's steps), leaping (a Barbarian) and
blade-warping (an Assassin with the skill) where the class has them; a skill key that selects nothing rebinds; a
stall logged with its flags and the input watched; the drink on the walk; a hit on the way noted; no new Idle or Slow
stretch on the walks.
*Step 9, done.* `ILegacyCombat` is retired: the file, its PublicAPI.Unshipped entries and `Bot`'s implementation (in
Bot.Combat.cs) are deleted. The two L1 reads take L1 roles, the only way they know about the fight and the walk:
`World.MonsterQueries` the act's difficulty through `World.IActMap` (`Act`, `KnownAct`; the `ActMapCache` implements
it, registered as one) and the class's attack through `World.IHurtCheck` (`CanHurt`; the `SkillTableAttack` implements
it), taken as `Lazy<IHurtCheck>` (the attack takes the monster reads); `World.ThreatTracker` her through the
`HeartbeatPlayer`, the grid last made through `IPlayerGrid.KnownGrid` (new; the `PlayerGrid`'s is the `WorldGrid`'s), and
the travel flag and the walk under way through `World.IWalkState` (`Travelling`, `Retreating`, `CurrentWalk`),
which `Navigation.WalkState` implements over the `Traveler`, the `Retreat` and the `Walker` (each through `Lazy`). The
fight's range is one constant, `ThreatTracker.FightRange` (18; `Bot.FightRange` refers to it). The combat's consumers
(`AreaClearer`, `BossFighter` and its two tactics, `FightEngine`, `HazardService`, `ProfileBuffs`, `ProfileSummons`,
`MeleeSwing`, `RangedPositioning`, `SkillTableAttack`, `SorceressMeteorTactics`, `Approach`, `BossKite`,
`CasterMeleeGiveUp`, `CurseEvasion`, `Kite`, `MoveIntoReach`, `SummonerPriority`, `WeaponSwapCast`) and
`Navigation.BuffInterjection` take her (`HeartbeatPlayer`), the act (`IActMap`), the grid (`IPlayerGrid`), the walk's
state (`IWalkState`) and the fight of one monster (`Combat.IMonsterFight`, the `FightEngine`): the same calls in the
same order. `CurseMarks` and `TargetBlacklist` are registered by `AddD2Automation` (over the game clock, as `Bot` made
them) and `Bot` resolves them. Departures, and why: (1) the act is asked through `IActMap`, not the `ActMapCache`
itself, and the fight of one monster through `IMonsterFight`, not the `FightEngine`, against convention (d), as
`IPlayerGrid` at step 8: the `ActMapCache` reads the game's map context and levels table, which the combat's and the
fight's tests have not (they set an act by hand), and the clear's and the boss fight's tests note or fake each fight
rather than run the engine and its tactics. (2) The constant lives on `ThreatTracker` (L1), not on `AreaClearer` or a
`CombatOptions` record: the threats on the way ask it and may not use L3. (3) The `WalkState`'s getter for the walk
reads the `Walker`'s `Current` as `Bot` did; nothing reads `Retreating` from it but the clear. (4) Only `CurseMarks`
and `TargetBlacklist` are registered (convention (b)): the `MonsterQueries` takes the attack (hand-built, over
`ILegacyFight`), the `ThreatTracker` the monster reads and the `WalkState` (over the hand-built traveller, retreat and
walker), the `HazardService` the movement (hand-built), the `RangedPositioning` the hazards, the `AreaClearer` the
fight engine (over `ILegacyFight`); each is registered with the last of those (step 10 for the engine and the attack).
Tests: `CombatTests`' and `FightEngineTests`' `Legacy` became `Roles` (fakes of `IPlayerGrid`, `IWalkState`, `IActMap`,
`IHurtCheck` and `IMonsterFight`, her read through the library's `HeartbeatPlayer` over `FakeGame.Heart`); the
monster reads with no act or attack are `FakeGame.NoCombatQueries` (the movement's, the session's and the
mercenary's tests); `FightTacticsGoldenTests` builds the tactics over the bot's `PlayerRead`, `PlayerGrid` and
`ActMap`; `FoundationServicesTests` checks `CurseMarks` and `TargetBlacklist` are one a provider.
Deferred live check (step 9): fights choose and give up targets as before (an immune monster skipped, a hopeless one
given up on and left alone after three unhurt tries, summoners first, a plain monster fought 12 s and a boss or
summoner 30 s, the Meteor at a pack); the oncoming-threat check while walking (a monster coming at her along the way
stops the step and is fought; while travelling only those worth their experience); ground fire and lightning
dodged; the curse evasion and the kite reading the act's levels; the boss fights (the portal first in an act boss's
level); no new Idle or Slow stretch.
*Step 10, done.* `ILegacyFight` is retired: the file, its PublicAPI.Unshipped entries and `Bot`'s implementation (in
Bot.Combat.cs) are deleted. Its consumers take what it forwarded to, the same calls in the same order: the casts' mana
is the `SkillMana`'s `CanCast` (`CorpseExplosionFollowUp`, `FightBuffs`, `ProfileBuffs`, `ProfileSummons`,
`SorceressMeteorTactics`, `LayTraps`; `SkillTableAttack`, which took the `SkillMana` already, asks it for both); the
walk straight at a spot (`Approach`, `AvoidRetaliation`, `ClearLine`, `NoDamageReposition`) is `Movement.IStraightWalk`
(new; `WalkMobility` implements it, `Bot.Walking` is given); the pictures are the `ProofTrail`'s `Proof` (`FightEngine`,
`DiabloBeamDodge`, both boss tactics) and the `IScreenshots`' `Screenshot` (the engine's give-up); the survival check is
`Survival.IFieldUpkeep` through `Lazy` (`FightEngine`, `SkillTableAttack`: its trips to town fight their way there); the
mercenary's kind `Town.IMercenaryKindCheck` (new; the `MercenaryService` implements it) through `Lazy`; the closing
line's skill the attack's `Selected` (the engine takes the `IAttackStrategy`). `AddD2Automation` registers
`FlinchWatch`, `MonsterMotionTracker` (the attack's and its Meteor's one tracker) and `WeaponSkills` (over the reader's
equipped items), over the clock, and `Bot` resolves them. Departures, and why: (1) two small roles, `IStraightWalk` and
`IMercenaryKindCheck`, rather than the concrete `WalkMobility` and `MercenaryService` (convention (d)), as `ITraveler`
and `ITownHealer` at step 7: the fight's tests and the golden replay of the tactics (FightTacticsSplit.txt's 29
"walk to" lines) note the walk rather than press keys, and the `MercenaryService` takes `ILegacyMercenary` until step
14. (2) The fight is not registered yet (the plan's step named `SkillCast`, `WeaponSwapCast`, the meteors, the corpse
explosions, the fight buffs, the attack's chain, the `SkillTableAttack`, the buffs, the summons, the `FightEngine` and
the `BossFighter`): each takes, directly or through one it takes, a role still hand-built by `Bot` (convention (b)):
the `SkillKeyBinder` and the `SkillMana` take the movement (`DefaultMovement` over the mobilities, whose
`WalkMobility` and teleports take the `Walker`, over `ILegacyWalk` until step 11), the `SkillCaster`'s and
`SkillHotkeys`' bot reads, the monster reads (over the attack), the `HazardService` (the movement), the `DoorService`
(`ILegacyNavigation`), the `FieldUpkeep` (the town trips), the boss fight the `Walker` and the `TownPortalService`
(`ILegacyTownPortal`). They stay hand-built in Bot.Combat.cs, the tactic list and the boss tactics in their order
with their `ForCombatKinds` wrappers as they were, and `Bot.PackOpener` keeps its rule (the meteors only once the
attack was made); each is registered with the last of its roles (the movement at step 11 or 12). Registering them then
as one factory each for the tactic list and the boss tactics, in Bot.Combat.cs's order, holds. Tests: `FightEngineTests`'
`FakeFight` fakes `IStraightWalk`, `IFieldUpkeep`, `IMercenaryKindCheck` and `IScreenshots`, its pictures through a real
`ProofTrail` (the key moments kept off its events), the attack a `KeptAttack` with Fire Bolt selected; the casts' mana is
the real `SkillMana` (`AttackRoles.Mana`: over the game's skills when the test has them, with the mana for them, else a
game whose skills table is empty, so every skill she has is free, as the fakes' `CanCast` had it);
`WindDruidProfileTests`' `Mana` is `AttackRoles.Mana()`; `FightTacticsGoldenTests`' `Kept` fakes the same roles over
the replayed bot, its mana the bot's `SkillMana` (FightTactics.txt and FightTacticsSplit.txt unchanged);
`FoundationServicesTests` checks `FlinchWatch`, `MonsterMotionTracker` and `WeaponSkills` are one a provider.
Deferred live check (step 10): a boss fight (Blood Raven, then Andariel) under `supervise.sh` with `--trail`: the buffs
and summons before the boss, the fight's pictures ("fighting Blood Raven" every 5 s, "Blood Raven killed") and the
closing line naming the skill used ("with FireBall"), the survival check drinking in the fight, the mercenary's kind
checked; the Sorceress's Meteor on a pack where a hop lands; a fight given up pictured ("gave up on ..."); the walks of
the approach and the steps off a lightning thrower; the screenshots of the fight and the kill; no new Idle or Slow
stretch.
*Step 11, done.* `ILegacyWalk` is retired: the file, its PublicAPI.Unshipped entries and `Bot`'s implementation
(Bot.Walker.cs) are deleted, with `Bot`'s forwarders only it called (`Describe`, `OncomingRange`, `Oncoming`, `GivenUp`,
`Hopeless`, `MonsterToFight`, `GivesExperience`, `TeleportTravel`, `FightRange`). Its consumers take what it forwarded
to, the same calls in the same order: the `Walker` takes a `WalkerRoles` (the spot's name, the cursor, the
`LevelExplorer` through `Lazy` for the spots passed, the `IWalkState` for the travel flag, the movement through `Lazy`,
the `TargetBlacklist`, the `ThreatTracker` for what ends a step early, the fight on the way and the Meteor through
`Lazy`); `TeleportTravel` moved onto the `Walker` verbatim with its comments (not retreating, the walk state's, and the
movement's `Can(Blink)`), and the oncoming errand asks it of the context's walker; `OncomingThreatInterjection` takes
the `ThreatTracker`, the `MonsterQueries`, the `TargetBlacklist`, the `IWalkState` and the fight (`Lazy`), with
`ThreatTracker`'s two range constants; `LootInterjection` the pick-up (`Lazy`), `ShrineAndChestInterjection` the chests
and shrines (`Lazy`), `BeltRefillInterjection` the belt; `LevelExplorer` the fight (`Lazy`) and `ThreatTracker.FightRange`;
`HiddenWallStuckHandler` and `GiveUpStuckHandler` the `IScreenshots`. `Bot.Walker` builds the five interjections in their
order (the oncoming threat, the buffs, the pick-up, the chests and shrines, the belt) and the stuck chain keeps its five
handlers in Bot.Navigation.cs's order. Departures, and why: (1) six small roles rather than the concrete classes
(convention (d)), as `IStraightWalk` at step 10: `Diagnostics.ISpotDescriber` (the `SpotDescriber`),
`Items.ICursorClearer` (the `InventoryKeeper`), `Combat.INearbyFight` (the `AreaClearer`), `Interaction.INearbyLoot`
(the `LootCollector`, its default range, as the seam asked), `Interaction.INearbyObjects` (the `ShrineUser`) and
`Survival.IBeltRefill` (the `BeltRefiller`): the walk's tests note each errand rather than run the fight, the pick-up
or the act's map, as the seam's fakes did. (2) The walker's roles are one parameter object, `WalkerRoles`, rather than
nine more constructor parameters (the walker takes fourteen besides). (3) The cycle edges (the explorer, the movement, the
fight, the Meteor, the pick-up, the chests and shrines) are `Lazy`; the Meteor's is `Bot.PackOpener` resolved once,
which is the attack's `SorceressMeteorTactics` made with it (its `NoPackOpener` branch never ran: the attack is made
first). (4) Nothing is registered yet (convention (b)): the `Walker` takes the `DoorService` and the `LevelExplorer`
the seam `ILegacyNavigation` (step 12), the oncoming errand the `ThreatTracker` over the hand-built `WalkState`, the
pick-up and the chests the `LootCollector` and `ShrineUser` over `ILegacyNavigation`; the walker, its interjections,
the `DoorService` and the stuck chain are registered with step 12, in these orders, and with them the movement (its
`WalkMobility` takes the walker) and so the fight that step 10 left hand-built. Tests: the seam's fakes (WalkerTests'
`Walk`, the `WalkSeam`s of InteractionTests, StuckDoorsWarpsTests and TravelerTests, MovementTests' proxy) became one
`WalkErrands` (Navigation/WalkErrands.cs) faking the six roles, `IScreenshots`, `IWalkState` and `IPackOpener`, each
call noted as before, over the library's own `TargetBlacklist`, `ThreatTracker` and `LevelExplorer`; the threats read
every monster as immune (what ends a step early never there, as the fakes' `MonsterToFight` was false), and the oncoming
errand's test puts the world's Zombie on her way ahead (`MoveWorld.Enemy`) instead of the fake's list, its monster reads
hurting all (`MoveWorld.Queries`). `DecisionGoldenTests.Teleport_decisions` fails in the full golden run (the Golden,
Architecture and World filters together) and passes alone and with its class, before this step as after (checked on
the step's base commit): it asks the `TeleportPlanner` and the grid, which this step does not touch.
Deferred live check (step 11): under `supervise.sh` with `--trail`, walks through a level with the oncoming fights (a
pack coming at her along the way fought first, "N coming at her along the way ahead"), the loot picked up, shrines and
chests used on the way and the belt refilled when quiet; by teleport, nothing fought on the way but a pack where a hop
lands (the Meteor first), the shrines alone taken; a level explored with the rooms passed counted; a stuck walk opens a
door, teleports over a hidden wall, waits out the mercenary, sidesteps or gives up with its "stuck" screenshot as
before; the panel names the walk's target as before ("walking to Akara", "the way into the Tower Cellar"); no new Idle
or Slow stretch.
*Step 12, done.* `ILegacyNavigation` is retired: the file, its PublicAPI.Unshipped entries and `Bot`'s implementation
(Bot.Navigation.cs) are deleted, with `Bot.ClearAroundAsync` (Bot.Travel.cs), whose one caller it was. Its consumers
(`LootCollector`, `NpcInteractor`, `ObjectInteractor`, `ShrineUser`, `DoorService`, `LevelExplorer`, `SeamCrosser`,
`Traveler`, the legs `CrossActLeg`, `ArcaneSanctuaryLeg`, `TownPortalHomeLeg`, `RouteLeg` and `RedPortalLeg`,
`WarpTraveler` with `LeverWarpObstacle` and `CoverWarpObstacle`, `WaypointTraveler` and `TownTripCheck`) take what it
forwarded to, the same calls in the same order: the act's map `World.IActMap` (the `ActMapCache`), the retreat
`World.IWalkState` (the `WalkState`), the object click the `ObjectInteractor` through `Lazy`, the click on a unit and the
hooked click `Steps.IUnitClicks` (`ClickAsync` and `InteractAsync`, with the `UnitRef` the bot made of the seam's
arguments), the potion and fight before each attempt at a warp `Navigation.AroundClearer` (Bot.Travel.cs's
`ClearAroundAsync` moved verbatim with its comment: nothing on a retreat, the drink, a fight within 10 when a monster
is within 8), the dialog closed after a waypoint that did not take her `INpcDialogOpener` (the `NpcInteractor`) through
`Lazy`, the failure the `ProofTrail`'s `Failure`, the mercenary's kind `Town.IMercenaryKindCheck` (the
`MercenaryService`) through `Lazy` and the repairs trip the `TownTripCheck` through `Lazy`. `AddD2Automation`
registers `NavigationMemory` (one a process), `AreaTransitionWaiter`, `WaypointRegistry` (over the registered
`IWaypointStore`, which the GoalHost registers as `BotStores.Waypoints`, and her as the `HeartbeatPlayer` reads her)
and `Cinematics`, and `Bot` resolves them. Departures, and why: (1) the act's map is asked through `IActMap`, not the
`ActMapCache` itself, as at step 9: the navigation's and interaction's tests set an act by hand, without the game's
map context and levels table the `ActMapCache` generates from. (2) The object click is a small role,
`Interaction.IObjectUse` (`UseObjectAsync`; the `ObjectInteractor` implements it), taken as `Lazy<IObjectUse>`, rather
than `Lazy<ObjectInteractor>` (convention (d)), as `INearbyLoot` at step 11: the doors', levers', covers', waypoints'
and portals' tests note the click and answer it ("use X"), as the seam's fake did, rather than walk up to the object.
(3) `ClearAroundAsync` is a Navigation helper of its own, `AroundClearer`, which the `WarpTraveler` takes, not a
member of the `Traveler`: the `Traveler`'s `RouteLeg` takes the `WarpTraveler`, so the warps asking the traveller would
be a cycle; its upkeep and fight are taken through `Lazy`, as the walk takes them. (4) Only the four roles above are
registered, against the plan's list (convention (b)): the `WaypointTraveler`, the `Traveler` and its legs, the
`WarpTraveler` and its obstacles, the `SeamCrosser`, the `LevelExplorer`, the `DoorService` and the `ObjectInteractor`
take the `Walker`, which stays hand-built (its pick-up, its chests and shrines and its explorer's town trips take
`ILegacyInteraction` until step 13, its movement and fight the `TownPortalService` over `ILegacyTownPortal`); the
`NpcInteractor` takes `ILegacyInteraction`, and the `TownHealer` the `NpcInteractor`. They stay hand-built in
Bot.Navigation.cs and Bot.Interaction.cs, the eleven legs and the four obstacles as explicit lists in their order (the
leg list as before: the other act, the Arcane Sanctuary, the waypoint passed, a portal home, the portal back, a waypoint
on the way, the route, the red portal, a portal home with no route, the waypoint home, the new game, whose
`NewGameLeg` takes the process's `NewGameFallbackBudget`, the GoalHost's registered singleton; the obstacles: the
lever, the cover, standing on the warp, a portal over it), and are registered with step 13 or 14. Tests:
`NavigationFakes`' `FakeNavigation` fakes the new roles (`IActMap`, `IWalkState`, `IObjectUse`, `IUnitClicks`,
`INpcDialogOpener`, `IMercenaryKindCheck`) and is the pictures of a real `ProofTrail` (`Proof`), so a failure is noted
"failure: ..." as before; `Objects` and `Dialogs` hand it out late; `TravelerTests`' and `StuckDoorsWarpsTests`'
fixtures build the legs, the warps (over an `AroundClearer` of the movement's upkeep and the errands' fight), the
obstacles, the doors and the explorer on the new collaborators; `WalkErrands.Explorer` builds the walk's explorer over
throwing fakes of the act, the mercenary and the repairs trip (as the seam's proxy did); `InteractionTests`,
`FightEngineTests` and `WalkerTests` likewise; `FoundationServicesTests` checks `NavigationMemory` and
`AreaTransitionWaiter` are one a provider. The solution compiles; the D2Dotnet.Automation.Tests (all) and the
SampleBot.Tests (all, built inside the repository, the architecture and golden tests and `NoRealInputTests` among them)
pass, but for `DecisionGoldenTests.Teleport_decisions`, which failed in the full run and once with its class and passes
alone and with its class on a second run, as seen since step 1 (it asks the `TeleportPlanner` and the grid, which this
step does not touch).
Deferred live check (step 12): under `supervise.sh` with `--trail`, travel across acts by waypoint (another act's town
through the town's waypoint, a waypoint on the way taken and one passed activated, "Could not activate the X waypoint."
never for one in sight), through warps (stairs, ladders, cave mouths: "Entering X (the warp at ...)", a potion and the
fight round her before each attempt, the hooked clicks aimed elsewhere after one that took her nowhere) and seams, into
the Arcane Sanctuary by its portal and back through the red portals (Tristram, the Cow Level's way back); home by a town
portal from more than a level away and by the waypoint; doors opened on the way and the Kurast Sewers' lever and the
trap doors over warps (the Ancient Tunnels', the Lost City's) used; the mercenary's kind checked and the repairs trip
while exploring a level; NPC dialogs opened and closed (a waypoint that did not take her closes the dialog); a failure
pictured in the trail; no new Idle or Slow stretch on warp, object or NPC clicks.
*Step 13, done.* `ILegacyInteraction` and `ILegacyTownPortal` are retired: the files, their PublicAPI.Unshipped entries and
`Bot`'s implementations (Bot.Interaction.cs's and Bot.Portals.cs's) are deleted, with `Bot`'s forwarders only they called
(`Shop.BeltLayout`, `IsImmune`, `GroundFire`, `InFire`, `MissileHalfWidth`, `DrinkIfNeededAsync`). Their consumers take what
they forwarded to, the same calls in the same order: the `DefaultPickupPolicy` the `IItemEvaluator` (the `GearEvaluator`'s
`IsWorthPickingUp` and `SlotOf`), `KeepPolicy.IsLooseScroll` with a full tome, the `IRestockPlan`'s `BeltLayout` and the
`FieldMode`; the `LootCollector` the `MonsterQueries`' `IsImmune` and the room made by the `InventoryKeeper`; the
`NpcInteractor` the `ProofTrail`'s `Proof`; the `TownTripCheck` the `FieldMode`, the town visit (`Town.ITownVisits`,
`VisitAsync(TownVisitProfile.Selling)`) and the `RepairService`; the `TownPortalService` a `TownPortalRoles` (her as the
heartbeat reads her, the act's map for the town and the routes, the object click, `IUnitClicks`, the `FieldUpkeep`, the
`InventoryKeeper`'s cursor, the `PanelCloser`, the `MonsterQueries`, the `AreaClearer`, the `IPlayerGrid`, the
`HazardService` with its `InFire`, `RangedPositioning.MissileHalfWidth`, the `TeleportMobility`, `IScreenAim` and the
`ProofTrail`). `ITownVisits` is implemented by the SampleBot's `TownTasks` (through a new `GameUi`, as the bot's selling
visit made it) and registered by the SampleBot's `GoalHost`; `AddD2Automation` registers the `PortalTracker`, which `Bot`
resolves. Departures, and why: (1) `TownVisitProfile`, `TownStep` and `TownTaskNames` moved from Activities (L4) into Town
(L3), verbatim, in a commit of their own: `ITownVisits`, a Town role, names the profile, and an L3 file may not use L4
(the layering rule reads the usings); the shipped PublicAPI entries are marked `*REMOVED*` and added again under Town.
(2) Small roles where the tests would otherwise need the whole concrete role (convention (d), as at steps 11 and 12):
`Items.IRoomMaker` (`MakeRoomForAsync`; the `InventoryKeeper`), `Town.IRepairBudget` (`RepairsAffordable`; the
`RepairService`), and `IsWorthPickingUp` added to `IItemEvaluator` (section 5.4's gear questions, the loot's among them)
rather than the policy taking the `GearEvaluator`. (3) The town's act map is asked through `IActMap`, not the
`ActMapCache` (as at steps 9 and 12): the town is the act's first town level (the `Traveler`'s rule, which `Bot.Town`
forwarded to) and a route's length `FindRoute(...)?.Count` (the `ActMapCache`'s). (4) The portals' roles are one parameter
object, `TownPortalRoles` (as `WalkerRoles` at step 11), its cycle edges `Lazy` (the object click, the survival check, the
fight, the teleport); the town trips take the visit and the repairs through `Lazy`, the pick-up the room. (5) Only the
`PortalTracker` is registered, against the plan's list (convention (b)): the `LootCollector` and the `ShrineUser` take
the walker (still hand-built), the `TownTripCheck` the `TownPortalService`, and that the `Retreat`, the movement and the
caster, all still hand-built; they stay hand-built in Bot.Interaction.cs and Bot.Portals.cs and are registered with
the walker and the movement. Tests: `InteractionTests`' `Rules` fakes the new roles (`IItemEvaluator`, `IRestockPlan`,
`IRoomMaker`, the monster reads' `IHurtCheck` through `MoveWorld.Queries`, `ITownVisits`, `IRepairBudget`) over a real
`FieldMode`, each call noted as before; the loose scroll is a real scroll beside a full tome; the NPC's screenshots are
the `ProofTrail`'s moments (`FakeNavigation.Moments`); `TownPortalTests`' `Legacy` fakes the portals' roles over an act of
five levels in a row (the routes the tests asked), the game's monsters through the monster reads, a real `PanelCloser`,
`HazardService` and `ProofTrail`; `FoundationServicesTests` checks the `PortalTracker` is one a provider. The solution
compiles; the D2Dotnet.Automation.Tests (all) and the SampleBot.Tests (all, built inside the repository, the
architecture and golden tests among them, `IsWanted` and `BeltLayout` included) pass, but for
`DecisionGoldenTests.Teleport_decisions` in the full run, which passes with its class, as seen since step 1.
Deferred live check (step 13): under `supervise.sh` with `--trail`, items picked up as before (gold, potions into the belt
by its layout, gear worth wearing or selling, quest items with room made for them, nothing with a monster she can hurt
close); a valuable find with a full inventory takes her home by town portal for the selling visit and back through the
same portal; town portals opened (cast from the tome's key, else a right click on it) and taken home, the portal back
taken when nearer, with the arrival's ambush rule (a pack at the portal in a hit-and-run level: straight back to town)
and the step clear of a boss at the arrival; her standing portal before a boss walked into; repairs trips when her gear
is nearly broken or broken; NPC dialogs that never open pictured in the trail; no new Idle or Slow stretch.
*Step 14, done.* `ILegacyTownServices` and `ILegacyMercenary` are retired: the files, their PublicAPI.Unshipped entries,
`Bot`'s implementations (Bot.TownServices.cs's, with `ChoresOn`) and D2Dotnet.Tools' `ReadOnlyTownServices` are deleted.
First, moved verbatim with their comments: TownChores' `StowCursorItemAsync` and `ClosePanelsAsync` (the seams'
`StowCursorItemAsync` and `StowCursorAndClosePanelsAsync`) into `Items.CursorStower` (`StowCursorItemAsync(ui)`,
`StowCursorAndClosePanelsAsync(ui)`, with `FreeSpot` and the grid's constants), and `SellLootHereAsync` with
`SellInOpenShopAsync` (the seam's `SellLootToSmithAsync`) into `Town.LootSale` (`SellLootToSmithAsync(ui)`,
`SellInOpenShopAsync(ui, items)`, with the shop's drop point); the visit's `GameUi` is passed in, and TownChores keeps
one-line forwarders for its own callers (its other closes, the keys, the sale). The consumers take what the seams forwarded
to, the same calls in the same order: the gold, the stash, the cube, the restock, the repairs, the identify, the cube
upgrades, the mercenary, the runewords made and the base hunt a `Town.TownServiceRoles` (her as the heartbeat reads her,
the act's map for the town, the `FieldMode` for `NoPotions`, the `InventoryKeeper` as `ICarriedItems`, `ICursorClearer`
and `IRoomMaker`, the `PanelCloser`, the `CursorStower`, the `ObjectInteractor`, the `NpcInteractor`'s dialog close and
the `LootCollector`, the last three `Lazy`, and the `ProofTrail`); the repairs the `LootSale`; the mercenary and the base
hunt the `Traveler` (`Lazy<ITraveler>`), the `WaypointRegistry` (`HasBeenInAct(act, the act's own)`, as `Bot.HasBeenInAct`
asked it) and the act's map for the difficulty and the seed; the mercenary the funds requests as `Town.IGoldRequests`
(`Request(gold, forWhat)`, which `Farming.FundsRequests` implements); the shops the reader and the town visit's
`MercenaryState` (`TownRoutine.State`) for whether the mercenary is dead (the seam's rule, moved verbatim into
`ShopService`, its one user); the restock plan her, the act's map, the `FieldMode` and `ICarriedItems`; the runeword
planner her read as a `Func<MainPlayer>` (the bot's `Player`, the tool's plain read). Departures, and why: (1) nothing is
registered, against the plan's list (convention (b)): every one of these services takes the bot's hand-built panels
(`InventoryPanel`, `GameUi`, `NpcDialog`, `VendorPanel`, the stash's, cube's and gold's), the walk's hand-built roles (the
objects, the NPCs, the pick-up, the travel) or the `InventoryKeeper`, and `SellPolicy`, `GearStashPolicy` and the
`RunewordPlanner` take the bot's `GearEvaluator` (`Bot.Items`, made by the bot); they stay hand-built in
Bot.TownServices.cs and are registered with the panels and the walk. The `RunewordPlanner` and the `SellPolicy` stay in
Bot.Session's lifecycle list, in order. (2) The roles are one parameter object, `TownServiceRoles` (as `TownPortalRoles`
at step 13), its cycle edges `Lazy`. (3) A small role, `Items.ICarriedItems` (`HasItem`, `KeysCarried`, `TownPortals`,
`LowestDurability`; the `InventoryKeeper`'s), so the restock plan's tests give what she carries without the keeper's
panels (convention (d), as `IRoomMaker` at step 13). (4) The planner takes `Func<MainPlayer>`, not the `HeartbeatPlayer`,
and the tool's runeword probe gives it `LiveGame.Player` rather than building read-only roles from `AddD2Automation`: the
planner asks for nothing but her, the tool references no DI extension, and a heartbeat's guards (End, a death, the stuck
watchdog) have no place in a read-only probe beside the bot; the bot's reads are what they were (its `Player`, a beat
each). (5) The moved waits are the town's `TownWaits.WaitAsync` (TownChores' `Wait` loop on the game's clock under the
same name, "TownChores.Wait", as the stage 63 moves made them), where TownChores slept synchronously; the clock and the
times are the same. (6) The town is the act's map's first town level (`IActMap`, as at steps 9, 12 and 13: the
`Traveler`'s rule, which `Bot.Town` forwarded to). Tests: `TownServicesTests`' `TownLegacy` gives the restock plan the
act's town (`IActMap`), a `FieldMode` and `ICarriedItems`, her through `FakeGame.Heart`; `ItemsTests`' planner reads her
from the fake game (`ItemsLegacy` gone); both seam facts now check the seams are gone (and `FundsRequests` is an
`IGoldRequests`, the `InventoryKeeper` an `ICarriedItems`); `ItemGridGoldenTests` calls `CursorStower.FreeSpot` (the
InventoryGrid golden file unchanged). The solution compiles; the D2Dotnet.Automation.Tests (all but the maps) and the
SampleBot.Tests (all, built inside the repository, the architecture and golden tests among them: Runewords, StashGrid,
CubePacking, InventoryGrid) pass.
Deferred live check (step 14): under `supervise.sh` with `--trail`, a full town visit: items identified (Cain, else the
tome), treasures stashed and upgrades taken out, the gold over the float stashed and what she lacks withdrawn, repairs at
the smith (loot sold to him when short of gold, the repair tried again), potions, scrolls and keys bought (none but the
cheapest while gold farming), cube rejuvenations and rune and gem upgrades made, runewords made in the bases carried,
the shops looked over and the bases hunted across the reached towns, the mercenary resurrected or hired (gold farming
asked for when he cannot be paid) and geared, an item left on the cursor put into the inventory before a panel closes,
and loot sold to the smith; `d2dotnet`'s read-only probes (the runeword probe among them) still run beside the bot; no
new Idle or Slow stretch.
*Step 15, done.* `ILegacyEquipment` and `ILegacyQuestSteps` are retired: the files, their PublicAPI.Unshipped entries and
`Bot`'s implementations (Bot.Quests.cs's, with `Bot.OldWeapon` and `Bot.GoToAsync`) are deleted, and so is the SampleBot's
QuestEquipment.cs. Moved verbatim with their comments and wait names: QuestEquipment (`AnvilAsync`, `WearOldWeaponAsync`,
`WearInHandAsync`, `Waiting`, the imbue panel's drop region and accept button) into `Items.QuestWeapons`, with the weapon
Khalim's Will replaced as its `OldWeapon` and TownChores' `SlotRects` (the worn slots on the inventory panel), which the
town chores now read from there; `Bot.GoToAsync` (the walk with the fight, in her level's grid, under
`Traveler.AsTraveller`) onto the `Traveler` as `GoToAsync`, which takes the walk (`Lazy<IWalker>`) and the `IPlayerGrid`
as optional constructor parameters. `EquipmentService` takes her read (`HeartbeatPlayer`: the seam's `CharacterName`, the
bot's `Player().Name`) and the clicks (`IWeaponSwap`, the `QuestWeapons`'). `QuestServices` holds, in the seam's place,
the roles it forwarded to: the reader (`ReadPlayer`, `ReadItems`, `ReadObjects`, `ReadMonsters`, `QuestState`, as the bot
read them), her read, the `Traveler` (`Town`, `TravelToAsync`, `GoToAsync`), the `Walker` with the `IPlayerGrid`, the
`LevelExplorer`, the `AreaClearer`, the `BossFighter`, the `ObjectInteractor`, the act's map for the presets, the
`LootCollector` (the pick-up, the quest items kept), the `InventoryKeeper` (`HasItem`), the `NpcInteractor`, the
`AreaTransitionWaiter`, the `WaypointTraveler`, the `HoradricCube` and the `ProofTrail`, each a property, and each of the
seam's members is a one-line member of `QuestServices` by the same name over its role, so the 20 consumers changed only
`Services.Bot.X` to `Services.X` (and `ILegacyQuestSteps` to `QuestServices` where a helper took the bot: `StaffProgress`,
`KhalimsWillProgress`, the GameAgent's facades, `ObtainRunewordActivity`); `QuestContext.Bot` is `QuestContext.Services`.
The town's WearOldWeapon task calls the `QuestWeapons` (its condition `KhalimsWillProgress.OrbSmashed(bot.QuestServices)`),
the bot's `ILegacyActQuests.AnvilAsync` the `QuestWeapons`' `AnvilAsync`. Departures, and why: (1) the quests call the steps
through `QuestServices`' members rather than each role directly: section 4.3 makes it the quests' one parameter object,
and keeping the members (one line each over the role, the same calls the bot made) keeps every quest's body as it was,
which a move should; the roles are public on it for what a quest needs beyond. (2) Small roles where the quests' tests
would otherwise need the concrete role (convention (d), as at steps 11 to 14), each implemented by the role it names with
exactly the members the quests call: `Navigation.IWalker` (the `Walker`), `ILevelExplorer` (the `LevelExplorer`),
`IWaypointActivation` (the `WaypointTraveler`), `Combat.IBossFight` (the `BossFighter`), `World.ILevelPresets` (the
`ActMapCache`, which gains `PresetPosition(area, objectClass)`, the `ObjectInteractor`'s `Act[area].FindPreset` over the same
act map), `Interaction.IQuestLoot` (the `LootCollector`'s `PickUpNearbyAsync(range)` and a new `KeepQuestItem`, the bot's
`QuestItems.Add`), `Interaction.INpcTalk` (the `NpcInteractor`), `Town.ITransmuter` (the `HoradricCube`), `Items.IWeaponSwap`
(the `QuestWeapons`), and `GoToAsync` added to `ITraveler`. (3) Nothing is registered, against the plan's list (convention
(b)): `QuestServices` takes the walk, the fights, the objects, the NPCs, the pick-up, the cube and the travel, all still
hand-built by `Bot`, and the `QuestWeapons` the bot's panels (`GameUi`, `InventoryPanel`), the `ShopService`, the
`LootCollector` and its `GearEvaluator`; they stay hand-built in Bot.Quests.cs and are registered with those roles. (4) The
quest weapons' log lines go through `ILogger` (Information, written by the `ActivityLog` as `Bot.Log` wrote them) in the same
words. Tests: `QuestFakes`' `FakeQuestBot` fakes the roles (each step noted in `Calls` as before), the game's reads a
`GameReader` over its fake game, her read a heartbeat, the trail a real `ProofTrail` whose moments are noted as "Proof ...";
`Services()` makes the real `QuestServices` over them, which the quest, goal and agent tests now run; `QuestShapesTests`
checks the seams are gone, the roles implement their small interfaces and each `QuestServices` step goes to its role;
`TravelerTests` checks `GoToAsync` walks with the fight in her level's grid under the travel flag and says so without a walk.
The solution compiles; the D2Dotnet.Automation.Tests (all but the maps) and the SampleBot.Tests (all, built inside the
repository, the architecture and golden tests among them, QuestRunner's included) pass.
Deferred live check (step 15): under `supervise.sh` with `--trail`, Charsi's imbue (an item she can wear onto the anvil,
her worn armour or weapon taken off for it when she carries none, the accept clicked, a rare back), Larzuk's sockets and
Anya's personalizing; Khalim's Will worn for the Compelling Orb, the orb smashed and her old weapon worn again (also by the
town's WearOldWeapon task after a restart mid-quest, by the id kept on disk); the Hellforge Hammer worn at the forge and the
old weapon back; Den of Evil, Sisters' Burial Grounds and the tomb quests (the Seven Tombs, the Summoner's) run their shapes
as before: the travel, the boss walked to as a traveller, the level explored, the fights, the chests and the pick-up, the
quest items kept, the NPCs talked to, the waypoint taken on arrival, the cube's transmutes, the trail's screenshots; no new
Idle or Slow stretch.
*Step 16, done.* `ILegacyActQuests` is retired: the file, its PublicAPI.Unshipped entries, `Bot`'s implementation and
Bot.Quests.cs are deleted (its two hand-built properties, `QuestServices` and `QuestWeapons`, are in Bot.Interaction.cs).
The roles it forwarded to are handed to the `QuestServices` together as `Quests.ActQuestRoles` (as `WalkerRoles` and
`TownPortalRoles` are), and each of the seam's members is a one-line member of `QuestServices` by the same name: the
act's number and difficulty over the `IActMap`; `Data`; `Profile` over the `CurrentGame`'s (the game scope's, else her
class's); the menus, in a game and at the character selection over the reader; `InputCount` over the `InputStats`; the
presets over the `ILevelPresets`; `NearestWalkable` over the `WorldGrid` in her level; `Enemies` over the `MonsterQueries`;
the walk without a fight over the `Walker`; an object by its unit over the `ObjectInteractor`; a monster by its unit over
the `FightEngine`; the fight that passes some over over the `AreaClearer` (`FightNearbyAsync` takes `worth`); the new games
over the `GameSessionManager`; the acts and waypoints on record over the `WaypointRegistry`; a waypoint activated over the
`WaypointTraveler`; the cinematics over `Cinematics`; the NPC's menu over the `ShopService`; the dialog closed over the
`NpcInteractor`; a key over the `IGameInput`; `Failure` over the `ProofTrail`; the quest log pictured over the
`QuestLogProof`; the anvil over the `QuestWeapons`; her portal over the `TownPortalService`; the inventory, the panels
closed and the orifice's panel over the new `Quests.QuestPanels` (the `InventoryPanel`, `GameUi`, `PanelCloser` and
`ImbuePanel`); the cursor over the `InventoryKeeper`; the mana over the `FieldUpkeep`. The acts parameter is gone from
every quest, tactic and errand, `Act1Quests.All` to `Act5Quests.All`, `SevenTombs.TrueTomb`,
`ArcaneSanctuary.ToCanyonAsync`, the `QuestCatalog` and its `Build`, and the `GameAgent`; their bodies changed only
`_acts.X` to `Services.X`. The bot's forwarders whose last caller was the seam went too (`FightAsync`,
`FightNearbyAsync`, `UseObjectAsync`, `OpenPortalHereAsync`, `ReturnThroughPortalAsync`, `ActivateWaypointAsync`), with
`Shop.ChooseOptionAsync` and `Shop.ChooseOptionByKeysAsync`. Departures, and why: (1) the quests take the steps through
`QuestServices`, not each role in their constructors, as at step 15. (2) Small roles so the quests' tests fake them
(convention (d)), each implemented by the role it names with exactly the members the quests call: `World.IWalkableGround`
(`WorldGrid`), `Session.INewGames` (`GameSessionManager`), `Interaction.ICinematics` (`Cinematics`), `Town.INpcMenu`
(`ShopService`), `Town.ITownPortalHere` (`TownPortalService`), `Items.IRewardAnvil` (`QuestWeapons`),
`Survival.IManaTopUp` (`FieldUpkeep`), `Steps.Panels.IQuestLogProof` (`QuestLogProof`) and `Quests.IQuestPanels`;
`ILevelPresets` gains `NpcPresets`, `LevelPlaces` and `PresetPositions`, `IWaypointActivation` `ActivateWaypointAsync`.
(3) The profile is a `Func<CharacterProfile>`: the `CurrentGame` is the DI extensions', above the library, and an
`ICharacterProfileProvider` alone would miss the game scope's. (4) `QuestCatalog` is not registered, against the plan's
list (convention (b)): it is built from the `QuestServices`, the `GearEvaluator` and the movement, all still hand-built
by `Bot`; the `QuestRunner` builds it until they are registered, and it is registered with them.
Tests: `QuestFakes`' `FakeActBot` is merged into `FakeQuestBot`, which fakes the `ActQuestRoles`' roles (each step noted
in `Calls` as before, a failure by the picture the trail asks for it), so every quest, goal and agent test runs the real
`QuestServices`; `QuestShapesTests` checks the seam is gone, the roles implement their interfaces and each step goes to its
role.
The solution compiles; the D2Dotnet.Automation.Tests (all but the maps) and the SampleBot.Tests (all, built inside the
repository, the architecture and golden tests among them, QuestRunner's included) pass. `Teleport_decisions` failed in one
of two full runs (a first landing 15609,5265 in the golden's 15603,5259's place) and passed in the other and twice alone;
nothing this step changed is in it, and its cause was not looked for.
Reviewed: each member of `QuestServices` against the seam's and the bot's forwarder it replaced, and each quest's body with
the rename undone: no defect found in what runs. One thing did change: the roles are made with the `QuestServices` (the
`QuestRunner` is, before a game is entered), no longer at the first call; `QuestRunner_is_made_without_a_read_of_the_game`
pins that making them reads nothing of the game and sends it no input.
Deferred live check (step 16): under `supervise.sh` with `--trail`, one quest of each act plays as before: the Den of Evil;
Radament's Lair, the Summoner and Duriel (the true tomb found, the staff put in the orifice, the portal left standing and
taken back after a death or a trip to town); Mephisto's moat trick (the mana topped up, the portal opened), the council, the
Golden Bird's potion drunk and the Hell Gate's cinematic; Diablo's seals; the cages, the Ancients and Baal's waves (Baal on
his throne passed over). Akara's respec and the rewards at the anvil, the missing waypoints activated, Warriv's, Meshif's
and Tyrael's ways east; the quest log's pictures in the trail; the end cinematic skipped and `NextDifficulty` starting a
game on the next difficulty; no new Idle or Slow stretch.
*Step 17, done.* `ILegacyFarming` and `ILegacyLevelling` are retired: the files, their PublicAPI.Unshipped entries, `Bot`'s
implementation (Bot.Farming.cs keeps the provider's `Funds` and `AreaDifficulty`) and the `QuestRunner`'s are deleted.
`CharacterBuild` is in `Build`: the record (its tables by class, `From` a plan) with the Strength goal as a function of the
difficulty and her level, all it read; what spends by it (`SpendPointsAsync`, `NextStat`, `StrengthFor`, `NextSkill`,
`Spendable`) is `Build.PointSpender`, moved verbatim over the `HeartbeatPlayer`, the reader, the `IActMap`, the skill
table, the `GearEvaluator`, the `IQuestProgressStore`, the profile and the caller's `GameUi`. `GoldFarmRun` and `BossRun`
take the `Farming.FarmRoles` (the reader, the act's map, the `ITraveler`, the `ILevelExplorer`, the `IQuestLoot`, the
`INewGames`) and each what only it asks: the gold farming her read, the waypoints on record, the `ITownVisits` and
`Farming.FarmingMode` (no potions, chests within 30, drops within 25 while on); the Countess runs the `ICarriedItems`, the
`ICountessTargets` and the `IBossFight`. `LevellingActivity` takes the `Activities.LevellingRoles`;
`LevellingAreaSelector` the act's map, the travel, her read, the waypoints and the quests; `EscalatingLevelPolicy` the
act's map and the reader. `QuestDone` and `EnterTristramAsync` are `Quests.LevellingQuests`', over the `QuestCatalog`.
Registered: `FundsRequests` (also as `IFundsRequests` and `IGoldRequests`) and `AreaDifficultyMemory`. The options stay
where the `QuestRunner` sets them (gold farmed below 1,000 from level 11, the Countess from level 12). The bot's
forwarders whose last caller was a seam went too (`ForgetPortal`, `IsAvoided`, `ObjectReach`, `ShrineReach`,
`PickupReach`, `HasItem`, `PickUpNearbyAsync`). Departures, and why: (1) `GoldFarmRun`, `BossRun`,
`LevellingAreaSelector`, `LevellingActivity`, `EscalatingLevelPolicy` and `PointSpender` are not registered, against the
plan's list (convention (b)): the travel, the explore, the pick-up, the session, the town visit and the gear evaluator
are still hand-built by `Bot`. The `QuestRunner` makes them (`Bot.PointsOn` the spender), and they are registered with the
roles they take. (2) Small roles so the tests fake them (convention (d)): `Build.IPointSpender` (`PointSpender`),
`Activities.ILevellingQuests` (`LevellingQuests`), `Items.ICountessTargets` (`RunewordPlanner`),
`Interaction.IPickupReach` (`LootCollector`) and `Interaction.IObjectReach` (`ShrineUser`). (3) One `PointSpender` a
`GameUi`, as the two callers each clicked through their own.
Tests: `LevellingFundsFarmingTests`' two seam fakes are fakes of the roles, the steps asserted in the same order, with the
real `Retreat`, `PortalTracker` and `FarmingMode`; the profile tests and the golden `CharacterBuild` ask the `PointSpender`
(the golden unchanged); new: the registered two are one a process, the farming flag on the field's mode, and
`LevellingQuests` over the real catalogue.
The solution compiles; the D2Dotnet.Automation.Tests and the SampleBot.Tests (all, built inside the repository, the
architecture and golden tests among them) pass.
Deferred live check (step 17): under `supervise.sh` with `--trail`, a level-up's stat and skill points are spent as before
(in the plan's order, Strength for her gear, the panels closed after) at the run's start, at a visit to town and while
levelling; below the level wanted she levels in the guide's areas (Tristram through the Cairn Stones' portal), comes home
from one too dangerous and goes elsewhere, not back by its portal, and leaves an area that drove her out twice at a level
out, also after a restart; below 1,000 gold from level 11 she farms gold first (no potions bought or drunk, chests and
drops gone for from farther off), sells in town, and the usual ways are back after; the Countess runs come after Akara's
respec, from level 12, for a runeword worth having; no new Idle or Slow stretch.
*Step 18, done.* The town visit is the library's. `Activities.TownTasks` (the SampleBot's TownTasks.cs, moved) holds the
ordered list of tasks, the names, conditions, why and why-not strings verbatim, the `TownRoutine` over it and the visit
under way (`TownVisit`: its chores and its `GameUi`), and implements `ITownVisits` (a visit asked without panels of its own
gets a new `GameUi`, as before). The tasks take the services through `Activities.TownTaskRoles` (the repairs, the
mercenary, the base hunt, the identify, the stash, the cube's upgrades, the runewords made, the restock, the gold, the
corpse's gear, the runewords, the pick-up, the quest weapons, the belt, the dialog's close and the quests' services, for the
Compelling Orb), not the `Bot`. The chores still the SampleBot's are reached through `Activities.ITownChores`, TEMPORARY
scaffolding deleted at step 19 (public, so listed in PublicAPI.Unshipped until then), one made a visit by the factory `Bot`
gives. `Shop.cs` and `StashPanel.cs` are deleted, and every `TownChores` member that only forwarded to a service (the gold,
the identify, the repair, the shops looked over, the base hunt, the mercenary, the grid's questions, the smith, Cain, the
whole visit), with `Bot.LowestDurability` and `Bot.RecoverQuestItemsAsync`, whose last callers those were; their callers
call the service.
Departures, and why: (1) `TownTasks` and the `TownRoutine` are not registered (convention (b)): the services they take are
still hand-built by `Bot`, which makes `TownTasks`; the `GoalHost` registers it as `ITownVisits`, as before. (2) The
`TownVisitState` is registered (also as `MercenaryState`): the roles now hold the mercenary's service, which read the state
off the routine, a construction cycle otherwise. (3) Whether the visit's hire went without for want of gold (TownChores'
`_mercenaryWantsGold`) is the `TownVisit`'s, so the hire and the hire with the sale's gold need no chore. (4) The tasks' own
views of the services' state (`RepairTask.NoRepairUntil` and the like) were read by none and are gone; the task classes are
internal, a task of one's own implements `ITownTask`.
Tests: the golden TownVisits asks the library's `TownTasks` (the golden unchanged), and that each visit has chores and
panels of its own while it lasts; `TownRoutineTests` that the mercenary's state is one a process; the inventory, stash and
vendor goldens and the shop's numbers ask the library's members (the goldens unchanged); the tests that only compared a
forwarder with its target went.
The solution compiles; the D2Dotnet.Automation.Tests and the SampleBot.Tests (built inside the repository, the
architecture and golden tests among them) pass, but for `DecisionGoldenTests.Teleport_decisions` in the full run: the
order-dependent Black Marsh line seen at steps 1 and 2; the DecisionGoldenTests pass when run on their own.
Deferred live check (step 18): the panel lists the town visit's tasks and reasons as before; a Full, a Quick and a Selling
visit run the same tasks in the same order; a mercenary the gold did not reach is hired after the sale of the same visit;
he is known dead by the shops' menu (the Trade row under Resurrect and Hire) and by the visit alike; no new Idle or Slow
stretch in town.

*Step 19, done.* The chores' own work is the library's, in six L3 services, verbatim with its comments, committed by group.
Gear: `Items.GearWearer` (the upgrades worn, a set's items, the wand on the weapon swap, whether something worn is broken;
the rings' slots) and `Town.GearShopper` (an empty slot filled from the smith's goods, her bow's ammunition). Inventory and
belt: `Items.InventoryPacker` (what she carries logged, the packing, the keys merged, the free block made again) and
`Town.BeltStocker` (whether the belt runs short, the potions topped up, the extra mana columns drunk). Selling:
`Town.TownSeller` (the visit's sale and who buys in each town, the leftovers identified and sold). The visit's ends:
`Town.TownVisitEnds` (whether she is in her act's town, her corpse there and its pick-up, the quick visit announced, the
close of a visit). They take the library's roles (the `TownServiceRoles` for her, the act's town, the cursor, the panels,
the dialog and the pictures), hold nothing between visits and are passed the visit's `GameUi`, as the town's other
services are. `TownTasks` calls them through the `TownTaskRoles`; a visit (`TownVisit`) has its panels and whether its hire
wants gold, no chores. Deleted: `TownChores.cs`, `Bot.TownVisits.cs` (`VisitTownAsync`: the callers ask `TownTasks`), the
temporary `ITownChores`, `Migration.ILegacyTown` with its PublicAPI entries, and `Bot`'s `ClearCursorAsync` and
`MakeRoomForAsync` forwarders, whose last caller was TownChores.
Departures, and why: (1) the services are not registered in `AddD2Automation` (convention (b)): the inventory keeper, the
panels, the gear rules and the stash they take are still hand-built by `Bot`, which makes them too (Bot.TownServices.cs);
the `GoalHost` registers the `TownTasks`, its `TownRoutine` and the `ITownVisits` from it, and the --town run resolves
them. They are registered at step 21, with the rest. (2) `TownRoutine` takes a small role, `Activities.IVisitedTown` (she is
in town, her corpse is, the close), which `TownTasks` gives it over the `TownVisitEnds` and the panels of the visit under
way: the routine knows no panels, and its tests and the golden visits close nothing. (3) The waits are awaited on the game's
clock under the same names, TownChores' `Wait` loop the town's `TownWaits` (as at step 14), and so is the 700 ms after each
potion drunk off the belt (`FreeBeltForHealingAsync`), which slept. (4) The hire, the hire with the sale's gold, the selling
visit, the shop's drop point and the worn slots' rectangles had moved already (steps 14, 15 and 18); `PotionReserve` was
read by none and is gone.
Tests: `TownRoutineTests` and the golden TownVisits close the visit through the `IVisitedTown` (the golden unchanged; its
conditions, the corpse, what is broken, the short belt and the leftovers, are asked of the new services), that each visit
has panels of its own while it lasts, and the buyers of every town asked of the `TownSeller`. The clicks of the moved
chores have no test of their own, as before.
The solution compiles; the D2Dotnet.Automation.Tests pass (467, built inside the repository). The SampleBot.Tests pass but
for two in the full run, each passing on its own: `DecisionGoldenTests.Teleport_decisions` (the order-dependent Black Marsh
line seen since step 1) and, once, `HeartbeatTests.LongClockWait_BeatsWithin_AndLastsWhatWasAsked` (14 beats counted for 15;
it passed four times over when its class was run alone, and tests the clock, which this step does not touch).
Deferred live check (step 19): a Full town visit with screenshots: the upgrades worn (a set's items together, a ring in the
right slot, the wand on the weapon swap, a quiver in the other hand), an empty slot's item and the arrows bought from the
smith, the inventory packed, the keys merged and the 2x4 block free, the right items sold and kept (the "Carried, not
sold" lines as before), the leftovers identified and sold, the mercenary hired with the sale's gold, the potions topped up
and the extra mana columns drunk; her corpse picked up in town; a Quick visit (its line, the broken item repaired or
replaced); the panels closed and the cursor empty after each visit; no new Idle or Slow stretch in town.
*Step 20, done.* No seam to the SampleBot is left: `ILegacyGoalRunner` and `ILegacyAgent` are deleted with their PublicAPI
entries, and with them the `Migration` folder and namespace. The SampleBot's `QuestRunner` is the library's, in three.
`Goals.ActivityPreparation` is what it did round each try (the seam's members, verbatim with their comments: the dialog
closed and the aim checked once a run, the low life, the start out of town, the corpse in town, the one-time lines, the
healer, the points, the keys, the rewards, the books, the Quick or Full visit; the try's title, potions rule and hook line;
the proofs and the ways out), over the `ActivityPreparationRoles`. `Goals.IActivityPreparation` is the role the
`GoalRunner`, its interrupt handlers and the `UnexpectedErrorHandler` take instead of the seam, with `BeginRun` (the first
look taken again at each difficulty) and `CollectRewardsAsync` besides. `Goals.QuestRunner` is the run: the goal, the
rewards, the "Every quest the bot knows is done" line, `NextDifficulty` and again; `Next`, `Activities`, `Catalog`, `IdOf`.
The `GameAgent` takes the `ITownVisits`, the `ITownHealer`, the `ITownPortalTrips` and the `Retreat`; its `Town.VisitAsync`
does what the seam's did (to town when she is out, the healer, the visit). Deleted: Quests.cs, Bot.Agent.cs, and `Bot`'s
forwarders whose last callers they were. `LevellingActivity` did not take the seam any more (step 17).
`AddD2Automation` registers the `PriorityActivitySelector` (and `IActivitySelector`) and the `ActivityContext`; the
`GoalHost` the `QuestCatalog`, the goal, the `LevellingAreaSelector`, the `IActivityPreparation`, the `GoalRunner`, the
`QuestRunner` and the `GameAgent`; --plan reads the activities, `IdOf` and the guide's areas from them.
Departures, and why: (1) the goal, the runner, the preparation and the agent are made by `Bot` (Bot.Goals.cs) and
registered by the `GoalHost`, not by `AddD2Automation` (convention (b)): the quests' services, the farm's roles, the town
visits and the session they take are hand-built until step 21. (2) A role `Steps.IAimCalibration` (the `GameWindowAim`'s
`Calibrate`, registered by `AddWindowsGameInput`), since the library cannot name the Windows aim. (3) The visits are asked
of the `ITownVisits`, which clicks through a `GameUi` of its own (as the town trips' have since step 18), not the
preparation's: all a `GameUi` keeps is the window's calibration, read from the same store. (4) The level wanted's and the
handlers' loggers, and every line, are as they were; the waits keep their names ("QuestRunner.ReadBooks").
Tests: `ActivityPreparationTests` (the first preparation's order and lines, once; the Quick and the Full visit; a start out
of town with and without a portal; the low life; the rewards asked once and only in their act's town; a book read; the
try's title, potions and hook line; the run over two difficulties; no type in the `Migration` namespace), `GoalRunnerTests`
and `GameAgentTests` over the new roles (the agent's retreat now the real `Retreat`); the QuestRunner golden is unchanged.
The solution compiles; the D2Dotnet.Automation.Tests pass (built inside the repository) and the
SampleBot.Tests. `LayeringTests`' exception for the seams is dead, and goes at step 23.
Deferred live check (step 20): a run from a new character: the first preparation's lines (the timings, stats, skills and
waypoints missing), the rewards collected from their givers, the books read, the quests in the catalogue's order,
`d2dotnet run act 2` through the `GameAgent`, and --plan's list and next pick.

*Step 21, done.* `Bot` is gone: every `Bot.*.cs`, BotClock.cs (the static clock and generation, `BotLogger`), BotDiagnostics.cs,
BotFiles.cs, BotHeartbeat.cs, BotRouteSource.cs, BotStores.cs and GlobalUsings.cs (the `Slot` alias; the exceptions' aliases were
Bot.Exceptions.cs's). `AddD2Automation` registers every role of the library, in partial files by area
(AutomationServiceCollectionExtensions.Character, Navigation, Combat, Survival, Town and Goals.cs), each a factory translated from
the property of `Bot` that made it: the tactics, the legs, the interjections, the stuck handlers and the lifecycle handlers in their
order, each list one registration; the interfaces aliases of the one instance (`TryAddRole`); what `Bot` passed as a `Lazy` or a `Func`
passed as one still. The act cache sets the gear evaluator's difficulty and runeword bases when it generates an act (was
`Bot.ActGenerated`). The SampleBot keeps its choices in SampleBotServices.cs (`AddSampleBot`): `BeatOnWait`, Akara's Trade height,
the gold farming, the Countess runs and the goal. `GoalHost.Run.cs` makes one provider once the game is attached and the hook is in
(the title screen and the character selection use its clock, stores and loggers with windows of their own) and asks it for each
role; the log, its reporter and bus are made first, for the hook's installation, and registered as instances. The watchers
(BotHostedServices.cs) are started with the provider. D2Dotnet.Tools' `GameSession.From(provider, output)` makes the commands'
session. The overlay's paths are `WalkRouteSource` (D2Dotnet.Overlay), which `AddOverlay` uses when no `IRouteSource` is registered.
Departures, and why: (1) "every role is registered by now" was not so: about 80 roles were still made by `Bot`, and were registered in
this step. (2) The preparation and the point spending share one set of the panels' clicks, as `Bot.RunUi` was, through a
private record of the registrations (`RunPanels`), keyed services being out; --spend-points clicks through it too, and --town's
visit through the `ITownVisits`' own. (3) `AddWindowsGameInput` reads her position by default as the beat's player, as
`Bot.Player()` did, so no host passes it. (4) `AddD2Automation` calls `AddCharacterProfiles`, so a profile registered before or
after it is used either way.
Tests: `TestBot` is replaced by `GoldenServices` (the SampleBot's own registrations over the replayed reads), from which the golden
tests resolve the roles; each has a clock, a log and a bus of its own. New `CompositionRootTests`: every registration resolves
(factories are opaque to `ValidateOnBuild`), any role may be the first asked, what `Bot` held once is held once, the lifecycle
handlers are one list in order. `NoSwallowedInterruptsTests`' list names the host's three catches by the library's types (the
aliases are gone; the same catches). The goldens are unchanged. The SampleBot.Tests (791), the D2Dotnet.Automation.Tests (483)
and the D2Dotnet.Tests without the Maps oracles (704) pass, built inside the repository.
Deferred live check (step 21): the whole Normal run under `supervise.sh` with `--trail` from a new character (the decisive check
that the wiring is faithful): the watchdog, hang probe and idle log fire as before, the overlay's paths draw, `d2dotnet
run/visit/home` commands work.
*Step 22, done.* The SampleBot is its composition root: Program.cs, BotOptions.cs, GoalHost.cs (the run modes, --plan's printout
and the exit codes) and SampleBotServices.cs (the goal, the gold farm and the Countess runs, Akara's click seed,
`BeatOnWait`), 394 lines in all. Moved, verbatim with their comments: the recording into `D2Dotnet.Automation.Diagnostics.Recording`
(`SnapshotRecorder`, `SnapshotRecording`, `RecordedInput`, `RecordedEntry`... public; the JSON context and its converters
internal) and its input decorator into Steps (`RecordedGameInput`, beside `InstrumentedGameInput`); the watchers into
`D2Dotnet.Automation.Diagnostics` (`Watchdog`, `HangProbe`, `IdleMonitor`, `ProofTrailWatcher`, each a `GameWatcher`);
GoalHost.Run.cs's entry into `GameAttachment.Attach` (D2Dotnet.Automation.Windows, `GameAttachmentOptions`: the program's name
for the mutex, read only, the launch, `Record` for --record; in the old order: the mutex, the launcher, the process, the
offsets, the recording, the missing offsets' warnings, the hook) and `AddAttachedGame` (the window, the input over window
messages or every send refused, the clicks), and `Session.GameEntrance` (the title screen, the offline character selected with
its pictures, the start, the not-in-a-game and the online checks). The DI extensions add `AddD2Dotnet(install)`, `RunLog` and
`AddRunLog` (the log made before the provider), `AddGameEntrance`, `AddGameWatchers` and `AddProofTrail`.
Departures, and why: (1) the watchers are no hosted services: no package references Microsoft.Extensions.Hosting (section 3.1,
`PackageTests`), so they are services of the game's provider, started together by `GameWatchers.Start()` where
`RunningBot.Started` was called (the same flow, the same order), and stopped as that provider is disposed, at the run's end,
rather than by the host a moment later. `RunningBot` and `BotWatcher` are gone. (2) `GameEntrance` is in Session (L3), not in the
Windows project (L2, which may not use `GameEntry`): it reaches the window through a Steps role, `IGameEntryWindows`, which
`AddAttachedGame` registers, and so is OS-neutral and tested without a game. (3) `--new-game`, `--town` and the other modes
are the GoalHost's switch, in the same order of precedence. (4) Against section 9's sketch, today's behaviour is kept: the
host gets no raw arguments and no section of it binds the automation's options (BotOptions turns the old flags into
configuration); the game's provider is one of its own, built in the GoalHost once the game is attached, since which input is
registered depends on the hook; `AddWindowsGameInput` takes the hook, and what the sketch gave it as options
(`LaunchIfNotRunning`) is `GameAttachmentOptions`'; the gold farm and the Countess runs are `PlacedActivity` registrations, and
the goal is `CompleteDifficulty` (since the final review `CompleteEachDifficulty`: only that goal goes on to the next difficulty,
which the run did after a goal of the host's own too).
Tests: `GameEntranceTests` (a game already, the title screen's keys, an online character and an online game refused, no
offline character to select, a look only, the pictures and the lines), `AttachedGameTests` (a second program of the name
refused; without a hook every send refused, and written down when recorded), `GenericHostTests` (the watchers' order, thread and
stop; exit code 1 before the run, a failed run's exception; the SampleBot's four files under 400 lines),
`CompositionRootTests` (the watchers resolve, in their order). `NoSwallowedInterruptsTests`' list follows the moved catch. The
SampleBot.Tests (796), the D2Dotnet.Automation.Tests (490), `PackageTests` and `NoRealInputTests` pass.
Deferred live check (step 22): a start from the title screen, and one from the character selection with another character
selected (the offline character played last chosen, "offline-character-selected" pictured); an online character refused with
exit code 1; `--plan` beside a running bot (no hook touched, the bot plays on); a second bot refused ("Another SampleBot is
running; stop it first.", 1); `--record` writing a recording with the clicks' "Target" entries; `--trail`'s pictures, the
watchdog's, hang probe's and Idle lines as before; Ctrl+C exiting with 1, End with 2.
*Step 23, done.* Stage 69 closed. `LayeringTests` lost the seams' entry and constant. `PublicAPI.Shipped.txt` took over every
entry of the Unshipped files, sorted; no seam's entry was left. The tests: a new project, D2Dotnet.Automation.Windows.Tests
(26 files); 34 files went to D2Dotnet.Automation.Tests, whose Linux job now covers the quests, the goals, the town, the
panels, the heartbeat and the stores; SampleBot.Tests keeps 6. Moved with them: the fakes several projects need, out of the
tests that held them (`RecordingGameInput`, `Privates`, `GoalFakes`, `GameAgentFakes`) and linked where they are used; the
trail's tests out of `ScreenshotTests` (`ProofTrailTests`, no Windows needed); the three QuestRunner golden tests into
`QuestRunnerGoldenTests`, over the SampleBot's registrations, as they pin its goal. The checks that the SampleBot keeps no
type that moved are one test (`SampleBotServicesTests`) instead of a line in each area's.
Departures, and why: (1) the public API is shipped rather than left in Unshipped, as this stage's first line asks. (2)
`NoMutableStaticsTests` stays in SampleBot.Tests (the one output with every assembly) and now reads D2Dotnet.Tools too.
The golden files are unchanged. Built inside the repository: D2Dotnet.Automation.Tests (971), D2Dotnet.Automation.Windows.Tests
(281), SampleBot.Tests (35, one of them since the review's commit) and D2Dotnet.Tests without the Maps oracles (704) pass.
*Step 23, reviewed:* the public API lists the same entries as before (but those marked removed), and the test methods
and cases are all there (the "keeps none" checks gathered in one). Put back, which that one did not hold: no input, hook or window
type of the SampleBot's own under any name, and none of its files reaching WinForms or the overlay directly (`SampleBotServicesTests`).
*Step 24, done.* Section 4 said a role is replaced by registering one's own first; that held for the interfaces
registered and for the consumers that asked by them, which was not all. (1) Registered now, as aliases of the one
instance: `ILevelPresets` (`ActMapCache`), `IWalkableGround` (`WorldGrid`), `INpcMenu` (`ShopService`),
`IQuestLogProof` (`QuestLogProof`), `IRewardAnvil` and `IWeaponSwap` (`QuestWeapons`), `IBeltRefill` (`BeltRefiller`)
and `ICountessTargets` (`RunewordPlanner`); and as roles of their own, made before inside another's factory with the same
arguments, `IQuestPanels` (`QuestPanels`) and `IImmunityPolicy` (`ProfileImmunityPolicy`). The factories that took the
classes for them (`ActQuestRoles` and `QuestServices`, `EquipmentService`, `BeltRefillInterjection`, the run's
`QuestLog`, `ImmuneTarget`, the SampleBot's `BossRun`) resolve the interfaces. (2) Where a service used only what the
interface has, its constructor, its field and its factory take the interface: `IWalker` (the boss tactics,
`LootCollector`, `NpcInteractor`, `ObjectInteractor`, `LevelExplorer`, `SeamCrosser`, `WarpTraveler`,
`StandingOnWarpObstacle`, `ArcaneSanctuaryLeg`, `WaypointTraveler`, `CorpsePickup`), `IStraightWalk` (two stuck
handlers, `CorpsePickup`), `ITraveler` (`NpcInteractor`), `IWaypointActivation` (`ActivatePassingWaypointLeg`),
`INewGames` (`NewGameLeg`, `DeathRecovery`), `IItemEvaluator` (`QuestWeapons`, `GearShopper`), `INearbyLoot` and
`IObjectUse` (`ShrineUser`), `INpcTalk` (`TownHealer`), `ITownHealer` (`GameSessionManager`), `INearbyFight`
(`FieldUpkeep`), `ITransmuter` (`RestockService`, `CubeUpgrades`), `ITownPortalHere` (`PortalFirstBossTactic`),
`INpcMenu` (`IdentifyService`), `IWeaponSwap` (`TownTaskRoles`), `IActMap` (`SpotDescriber`, `WorldGrid`,
`FieldUpkeep`, `SurvivalContextReader`), `IGameClock` (`IdleMonitor`, the entrance, the attached game's window and
input) and `IScreenAim` (`StallDiagnostics`); the `GoalHost` asks by interface too (`--plan`'s levelling areas through
`ILevellingAreaSelector.Choose`, which is `GuideAreas`). Every instance, lifetime, `Lazy<T>` and `Func<T>` is as it
was, so nothing she does changes.
Departures, and why: (a) no interface was widened, so the consumers that use more keep the class; section 4 lists them
and what that means for a replacement (`IMercenaryKindCheck` has none left to change: the two that resolve the
`MercenaryService`, `BaseHunter` and the town's tasks, ask for the hire and his gear). (b) `IVisitedTown` is not
registered: it is private to `TownTasks`. (c) The changed constructors are edited in `PublicAPI.Shipped.txt` (31
entries of D2Dotnet.Automation, one of .Windows), as step 23 did: nothing has been published; the Unshipped files stay
empty.
Tests: `RoleRegistrationTests` (the whole of `AddD2Automation` over stand-ins for the host's window and input, no game
installed: each alias the same instance as its class; an `IWalker` registered first is the one every consumer of the
interface holds, found by walking the roles' fields; the same for the quests' panels, the immunity's policy, the
presets and the NPC menus; and a public role interface the library implements without a registration fails, unless
listed with its reason: the fixed lists and chains, the markers, the optional and the host's). The goldens are
unchanged.
*Step 24, reviewed:* no change of behaviour found: each interface has the class's signatures and defaults (but the
`INearbyLoot` pick-up, which is the class's default range), the SampleBot registers none of the roles itself, and every
service that still takes a class uses a member its interface lacks. Section 4's lists gained the roles they left out.
Deferred live check (step 24): a run starts and walks, talks, loots and shops as before (the wiring only changed).
*Step 25, done.* Comments only, in D2Dotnet.Automation: what the stages' headers and XML docs still told as present
(the seams, the bot's forwarders, the SampleBot's aliases, work "until it moves") is in the past, or names the role
that does it now; the history stays. `TownVisitState` is a singleton like the town's services: scoping it to a game
(section 8.3) would be a behaviour change of its own.
The wait names `TownChores.*` and `SkillBinder.Bind` are kept on purpose, though their classes are gone: the idle log
compares with stage 1's baseline by name.
Deferred live check (step 25): none of its own (no code changed).
*Step 25, reviewed:* every line the step changed in the code is a comment, so no behaviour changed. One comment was
wrong (the corpse's pickup and the healer turned asynchronous at stage 64, not 63: `DeathRecovery`), and some still told the
old state as present: the fallback profiles and the profile's slots, the activity's context, `IMovement`, the restock's
`UsesMana`, two names of `Bot`'s gone, and two comments in the tests. Comments again, nothing of its own to check live.
*Step 26, done.* No code changed. The `behaviour:` commits made beside the last steps (the smith and a broken item worth
repairing, the rest before a hop, the route round packs, a fight left early, the price the game shows) had left 31 lines in
D2Dotnet.Automation's `PublicAPI.Unshipped.txt`. They are in `PublicAPI.Shipped.txt` now, as at step 23: the 25 new entries
in their sorted place, and the six marked `*REMOVED*` (the old constructors of `RepairService`, `WalkerRoles`,
`FightEngine` and `OncomingThreatInterjection`, the old `BuyThisAsync` of `ShopService` and `VendorPanel`) taken out, as
nothing has been published. That makes 4468 entries, and every Unshipped file is empty again. The text above counts them,
and names `Survival.IHopRest` among the role interfaces.
Deferred live check (step 26): none of its own (no code changed).
*Step 27, done.* No behaviour changed. `NoMutableStaticsTests` looked only at a field's declared type, so a plain
`Dictionary` behind `IReadOnlyDictionary` passed. It now reads the value of each static readonly field declared as a
read-only interface and reports a mutable collection there; it lets through the frozen and immutable types, the `ReadOnly*`
wrappers, the compiler's lists behind collection expressions and empty arrays (nothing to change), and leaves out open
generic types, which have no value to read. Over every assembly it found two, both frozen now: `TrapPlacement.Units` and
`SnapshotRecording.Types` (ordinal, as before). Their public types are the same, and they are only looked up by key, so
their order does not matter. The test proves itself on a probe with both kinds.
Deferred live check (step 27): none of its own (a `--record` run still writes its recording: step 22).

## Stage 70: Docs site

`docs/docfx.json`, `toc.yml`, `index.md`, the articles of section 11 and
`.github/workflows/docs.yml`.

*Verify:* the workflow publishes to GitHub Pages; `--warningsAsErrors` green.

*Done.* No behaviour changed. DocFX 2.82.0 is a local tool (`.config/dotnet-tools.json`); locally
`dotnet docfx docs/docfx.json --warningsAsErrors --serve` builds the site and shows it (after
`dotnet build analyzers/D2Dotnet.Analyzers -c Release` in a fresh clone: DocFX builds nothing, and warns without it). Getting started, six how-tos, the
layers, safe points and interrupts, scopes and state, and the five encounters are written from the code as it is; every
public interface of `D2Dotnet.Automation` names its default and shows an example. Departures, and why:
- *The samples are a project*, `docs/samples`, and not text in the articles and comments (section 11): one that no longer
  compiles fails the solution's build. `DocsTests` (D2Dotnet.Automation.Windows.Tests) fails on an interface without its
  remarks or example, a region that is missing or shown nowhere, code in an article that is not compiled, and a sample's
  registration that does not resolve.
- *The how-tos register what exists.* The `Add...<T>` helpers and `AddGoal` of section 4 are not built: a boss tactic is
  added by registering the `BossFighter` with one's list, a town task by an `ITownVisits` with a `TownRoutine` of one's own.
- *This document is not on the site*: it is the plan, with its history. `docs/explanation` says what came of it.
- *The csproj files no longer list `PublicAPI.*.txt`* as additional files: the analyzer's package adds them itself, and DocFX
  warned of each twice. `PackageTests` checks that they are not listed, and that they exist.
- *The metadata is of the four packages of section 11*: `D2Dotnet.Overlay` and `D2Dotnet.Tools`, packages since stages 66 to
  68, are named on the front page and have no API pages.
Deferred live check: the repository's Pages set once to "GitHub Actions" (Settings, Pages, Source), then, with the branch
on `main`, the `docs` workflow's deploy job green and the site open at its address; and Getting started's bot built as the
article says and run against the game: it enters a game, names its profile in the log and walks to its first quest
(screenshots), and End stops it.

## Stage 71: README

Rewritten show-first (section 11), with the mermaid diagram of section 10.

*Verify:* the diagram renders on GitHub; every link resolves.

*Done.* No code changed. The README opens with Getting started's bot, then the diagram, five highlights, the main types, a
`GameAgent` script and a read-only sample, the SampleBot, and the links. `DocsTests` checks that its code is in the
compiled samples, that its links to the repository's files resolve, and that its diagram is section 10's and names only
types, projects and registrations of `src`. Departures, and why:
- *The sample is not section 4.1's*, whose `AddGoal` and `GoalHost` are not built, but the one that runs today.
- *Section 10's diagram is redrawn* from the code, laid out to fit GitHub's frame whole (it cuts a taller one) (the `GameAgent`, the entrance, `GameAttachment`, `CurrentGame`, the real
  names of the activities and mobilities), and is in `docs/explanation/layers.md` too, as this document is not on the site.
- *What the old README told of Reign of the Warlock* is in `docs/memory.md`, and the usage of each part where it was already
  told: `docs/maps.md`, `docs/memory.md`, `src/D2Dotnet/Files/README.md`.
- *The packages had no README*: `src/Directory.Build.targets` packs `src/PACKAGE.md` as theirs.
- *d2go's own repository is gone* (404): the credit stays, its link is the fork's that the port was made from.
`D2Dotnet.Tools` does not pack (NETSDK1146: a .NET tool cannot target net10.0-windows): it is no package, and
`dotnet run --project src/D2Dotnet.Tools` runs it, as the README says.
Deferred live check: the link to the site (ffmathy.github.io/d2dotnet), 404 until stage 70's deploy; and the README's bot,
which is the same check as Getting started's at stage 70.

**Gear and runewords, `behaviour:` commits after stage 71** (the gear investigation of 14 December 2026, her Leaf worn at
level 59 with the runes of a Spirit and an Insight in the stash):
- *A synergy weighs as one.* `SkillTrait.Synergies` (skills.txt's `skill('Fire Bolt'.blvl)`: the points spent only) tells
`GearEvaluator` which maxed skills only feed an attack: weight 1, not 12. The golden ItemRules changed with it.
- *No wanted base left lying.* `IItemEvaluator.IsBase` makes one as valuable to `DefaultPickupPolicy` as a rare;
`RunewordPlanner` plans for a dead mercenary as he was last seen in the run, asks for the highest level of the base and its
runes, and logs each base seen once a game (`LogSeen`).
- *Sockets* (`D2Dotnet.Data.SocketRules`, `RunewordPlan.Route`): a base can have the least of its own `gemsockets` and its
type's `MaxSockets1` to `3` by item level. The item level is not read, so a plain base counts only when every level of the
difficulty gives the sockets wanted. Larzuk's reward (`ISocketBases.ForLarzuk`, asked by `RewardsActivity` through
`ActQuestRoles.SocketBases`) waits for such a base whose runeword is within a tenth of the best a shop's base would make;
the cube's recipe (`RunewordCrafter.SocketInCubeAsync`) is used at even chances or better, with the better runeword's runes
left. `ISocketBases.KeepsGem` keeps the recipe's colour from the rejuvenations (`ProfileRestockPlan`, `RestockService`,
`StashService`), and `CubeUpgrades.NextForSockets` combines it up to one perfect gem, the stash full or not.
- *Shops* (`D2Dotnet.Data.ShopSupply`, `BaseHunter.Round`): the vendor columns after `NightmareUpgrade` and `HellUpgrade` say
who can have a kind; only they are visited, and one seen with twenty of a kind and never the sockets (`ShopSocketRecord`,
`shop-sockets.txt`) is not asked for it again. A plain base a shop always has is worth a look's gold, not a round's.
- *A pair of hands* (`GearEvaluator.PairOfHands`, `RunewordPlan.Partner`, `GearWearer.WearPairAsync`): a one-handed weapon and
a shield she owns weighed together against a two-handed weapon, worn weapon first, the old one back when the shield fails.

Sources: the installed game's tables, https://maxroll.gg/d2/items/sockets (the caps, Larzuk, the cube's rolls) and
https://locbones.github.io/D2R_DataGuide/ (the vendor columns). Deferred live check: the log's "On the ground:", "In ...'s
shop:", "Larzuk's sockets wait:", "Asking ... for a ..." and "the cube gave the ..." lines, each against a screenshot.

**Monsters immune to her one element (2026-12-14).** What a Fire Sorceress meets, read from the game's tables, and what the
build does about it:

- *Nightmare stays fire.* Its required path has the Grand Vizier of Chaos (125) and Baal's first wave (100) immune to fire
and Lister near it; the Doom Knights (100) can be passed. The numbers worked out for 72 points: fire alone does 3,800 a
second to Diablo and Baal where Frozen Orb with Fire Ball does 2,000. Akara's reset is one a difficulty, and used.
- *Static Field is cast* (`CharacterProfile.LifeShare`, `LifeShare`, `ShareOfLifeCast`): from where she stands, at a boss in its
reach or three that resist half her attacks, down to 10 over the difficulty's floor; by the mercenary's side at a boss
immune to her. Two casts that take nothing, and it is let be for 20 s. Six points of it come before Fire Mastery's 20.
- *The seals are the Sanctuary's errand, not its packs* (`FieldMode.Passing`): the hops are laid round a pack where one lands,
immune ones counted, and what resists three quarters of her attacks is not stopped for. With no way round it is as before.
- *What is left of a resistance is hers* (`ResistancePierce`, asked through `MonsterQueries.Resistance(player, ...)`): for any class
and element, a Sunder Charm's 95, then the curse (a fifth of it on what was immune), then her items' "-x% to enemy
resistance", then a mastery that pierces (a fifth again), never under -100 (https://maxroll.gg/d2/resources/immunities,
https://maxroll.gg/d2/resources/sundered-charms). The choice of attack, what is immune and what hardly hurts go by it. Not
counted: Conviction, whose level on a monster is not read; a Sunder Charm has no worth as gear yet (70 to 90 of one's own
resistance is its price).
- *Two elements in Hell, when allowed* (`Profiles.OrbFireSorceress`, the SampleBot's `--hell-respec`): there one kind of the
High Council, the Infector, Talic, two of Baal's waves and Lister are immune to fire, and none of them to cold. Off by
default, as a reset cannot be undone. The choice between the two is the table's (`HitsPerCast`), target by target.

Deferred live check: the log's "StaticField at the ..." lines with the boss's life falling after each, "Round the ... monsters
in sight" in the Sanctuary; and, once allowed, "Respec at Akara" in Hell with Frozen Orbs at the fire immunes after it.

**The Chaos Sanctuary (2026-12-14, after runs 2653 to 2665).** What drove her out of it, or killed her, try after try at
levels 59 to 61, each cause read in the log before it was changed:

- *A curse is not waited out* (`CurseEvasion`, `SurvivalOptions.CurseCrowd`). She hopped off any monster within 14, eight
times a fight, and stood waiting with none near: 71 hops in five runs, 40 of them from a single monster, and the mana gone
with no shot fired. Now one hop a curse, out of three or more, to a landing clear of them all (`OutOfThePack.Landing`);
otherwise she fights. The survival's `CurseMargin` counts whole with a unique or champion about or six monsters, half
with three, not at all for fewer. The golden fights' "cursed" lines changed for this, and only those.
- *A boss she cannot hurt is her mercenary's* (`MercenaryBossFight`, held by `BossRounds`). The Grand Vizier of Chaos is fire
enchanted on a class of 75 fire resistance in Nightmare (`superuniques.txt`, `monstats.txt`): immune to fire in every game,
and Diablo waits for his death. "Left for another game" never ends there. With a profile whose `ImmunityFallback` names the
mercenary (the Sorceress's does now) and him alive, she fights what she can about the boss, keeps 9 to 18 from him and logs
his life every 5 s; it is given up when the mercenary dies or takes nothing off him for a minute.
- *The Sanctuary is entered from cleared ground, a side at a time* (`DiabloSealsTactic`, `ChaosSanctuaryProgress`). The seals
nearest first led through the middle by teleport (32 to 47 monsters in sight), and the seal boss came on top of them. Now a
portal at the entrance, `FieldMode.Clearing` until the seals are done, and De Seis, the Infector, the Vizier in that order.
A seal boss a fight leaves alive is gone back to (and named when he stays so) rather than Diablo waited for; a town trip is
gone on from. Before the Vizier a build he is immune to has its mercenary alive (`NeedTownException`, twice a game).
- *Potions at a key's press* (`DefaultSurvivalPolicy`, `HopRest`, `GearEvaluator.BeltRow`). The inventory's panel holds her
still: within 8 s of a potion taken from it she was dead or out of the game after 39% of the rejuvenations, 15% of the
healing and 8% of the mana potions (2,665 runs' logs). Healing, mana and rejuvenation potions are drunk from the belt alone
(antidotes and thawing potions are carried). The belt is refilled
before a hop with nothing near, as the walk's own refill does not run on a trip by teleport; and a belt's row weighs 35 of
life, not 10, so that one of four rows is worn over an affix of 60 life.
- *Levelling by what an area gives* (`AreaDifficultyMemory`, `LevellingActivity`, `TryOutcome.Died`). Two flights at a level took
an area off the list whatever it gave: at 60 and 61 the River of Flame, the City of the Damned and the Plains of Despair
went, after trips of 0.5 to 3 million experience, and the Chaos Sanctuary, the hardest, was always first though it gave 0.1
to 0.7 million. Now a flight after a trip that gave 5% of a level or more does not count (a death always does:
`TryOutcome.Died`); each trip's experience and time, the way back included (at most 5 minutes of it), are added up for the
run, and from two trips on an area that gives under 60% a minute of the best one's rate is left for it, with a new game
when nothing better is left. Mephisto's lair is no place to level.

**Quest rewards (2026-12-14, `behaviour:` commits)**

- *An errand has its own name and tries* (`IQuestActivity.IsErrand`). The rewards, the waypoints, the way on and Akara's respec
went under the id of the quest they go with: `--plan` listed "Act4TerrorsEnd" four times, "to do" beside "done", and a
failed trip for a waypoint counted as a beating by Diablo. Now "Act4Rewards", "Act4Waypoints", "Act4ToHarrogath",
"Act3HellGate", "Act1Respec": their own hard tries, and no boss level of the quest's. The parts of one quest (Khalim's, the
staff's) are no errands: their tries count together as before. The golden list says so of each errand ("not waiting for the
guide's level"), and nothing else in it changed.
- *Her own weapon back after a quest's* (`IWeaponSwap.WearOldWeaponAsync` says whether it is, `EquipmentService`). Run 2617: the
clicks at the Compelling Orb failed, the weapon was forgotten all the same, a Cloudy Sphere picked up went into her empty
hand, and "another weapon in hand" let her walk the Durance of Hate with it for two and a half minutes, her staff in the
inventory. The weapon is now forgotten only once one of hers is in hand; while it is remembered and carried it is worn
whatever is in hand; the goal runner's preparation wears it before anything else is begun, in the field too; the town's
chore asks the `EquipmentService`, so it is the one remembered, after the forge as after the orb; and a new game forgets it
(its unit id is another item's there). The will or the hammer is left lying only once its quest is done.
- *An object that takes more than one blow is struck blow after blow* (`IObjectUse.StrikeObjectAsync`). The orb gives way at the
second hit and the forge at the third once the stone is set and it stands open (D2MOO, the classic game rebuilt:
[A3Q5.cpp](https://github.com/ThePhrozenKeep/D2MOO/blob/master/source/D2Game/src/QUESTS/ACT3/A3Q5.cpp) `nHits < 2`,
[A4Q3.cpp](https://github.com/ThePhrozenKeep/D2MOO/blob/master/source/D2Game/src/QUESTS/ACT4/A4Q3.cpp) `nHits <= 2`; Reign
of the Warlock's logs agree with the counts). `UseObjectAsync` waited four seconds after each click for what only the
last does and then walked to another side, and the quests waited 1.5 s more: 11 s at the forge in run 2662, 13 s at the orb
in run 2617. Now the next click goes as soon as her own blow is over, from the same spot; only a click that did not land
moves her; each blow is logged with its time, her mode and the object's.
- *A quest boss's drop is picked up where he fell before she goes anywhere* (`BossLoot`, `QuestServices.KillBossAsync` and
`KillUnitAsync`). Andariel, Duriel, Mephisto, Diablo and Baal roll a better treasure class the first time
(`TreasureClassQuest` of [monstats](https://raw.githubusercontent.com/blizzhackers/d2data/master/json/monstats.json)), and
Radament, Izual, the Summoner and Nihlathak their own; yet the clear-area quests, Duriel's, Mephisto's at the moat and
Baal's took nothing (Izual dead at 02:28:14 in run 2649, the portal home at 02:28:17), and the others looked about her, not him.
Now the body is waited for, what is about him fought, and what lies within 30 of where he fell taken: "Looted Izual: 3
things taken (...)". Until then it is owed (`OwedLoot`): after a trip to town the `ActivityPreparation` goes back for it before
anything else, twice at most; a new game forgets it with a line. The fixed 2 and 3 s after the last three acts' bosses end
as soon as the quest log counts the kill.
- *The Hellforge's reward is safe against what comes between.* She was drawn off by monsters, a full bag or a fight while the
souls rose, and nothing sent her back (run 2662). Before the first blow the monsters within 30 are fought, her mana topped
up and room made for a rune and four gems; below 60% life she heals in town first, with the hammer and the stone as they
are. The stone set on the forge is seen (its mode is opened), so the second try in a game no longer stops at "Cain gave no
Mephisto's Soulstone". From the last blow the reward is owed like a boss's drop; she fights while it is waited for, and a
rune that lay there before is not taken for it. Once a difficulty: next seen live in Hell.
- *Rewards given on an anvil are not talked for* (`QuestRewards.IsGivenOnAnAnvil`): Charsi's imbue, Larzuk's sockets and Anya's
name are taken by the `RewardsActivity` alone; the round of the givers talked to Larzuk and Anya eleven times in run 1059
with the reward waiting after each. Room is made before the talks that hand something over, three cells for Qual-Kehk's
Tal, Ral and Ort, two by two for Malah's scroll ([misc.json](https://raw.githubusercontent.com/blizzhackers/d2data/master/json/misc.json));
what came is told, and picked up when it lies at her feet.
- *One line at each start says what is still owed* (`QuestRewards.Line`): "Rewards waiting: Charsi's imbue (needs a plain item
without sockets)" or "Rewards waiting: none", with what waited when she was last in each other difficulty
(`rewards-waiting-<character>[-<difficulty>].txt`). The panel has the same, by the event `RewardsWaiting`, while any waits.
**Charsi's imbue gets its item** (`IImbueBases`, default `ImbueBases`). While Tools of the Trade waits for its reward one plain item (normal or superior, no sockets, wearable now, no runeword's base) is picked up, kept from the sale and bought, for her head, hands, waist or feet: a circlet first, else the two slots whose worn items are worth least to her; a belt only with four rows; nothing where she wears a runeword, never her weapon. `BaseHunter` buys it only in shops it looks over anyway; `RewardsActivity` is open for Charsi only with such an item, so there is no trip without one. No shop sells a plain exceptional glove, boot or belt (armor.txt's vendor columns and `NightmareUpgrade`: Light Gauntlets and their like are the best in Nightmare). Rules: https://www.theamazonbasin.com/wiki/index.php/Tools_of_the_Trade (the item level is the character's plus four, whatever the base's).

**Towns, gold and the time they cost (2026-12-14, `behaviour:` commits; causes read in the logs of runs 25 to 2676)**

- *Buying* (`PurchasePace`, `BeltFill`, `VendorPanel.BuyFillAsync`). Shift and a right click fill the belt or a tome in one purchase
([controls](https://classic.battle.net/diablo2exp/basics/controls.shtml)); the half second the game wants between two
purchases is kept across every kind and shop, and no longer slept after the last.
- *The panels* (`ClockPolls`, `VendorPanel.ShownAsync`, `CloseDialogAsync`). The cube, the shops and the talks go on as soon as the
game shows what was waited for; the old sleeps are the limits. Fixed waits stay where memory tells nothing (the menus' keys,
the gold dialog).
- *Gold* (`GoldService.DepositOver`, `Movement(carried, personal, shared)`, `BringWithinReachAsync`). Vendors draw on the personal
stash tab but not on the shared ones ([forum](https://us.forums.blizzard.com/en/d2r/t/shared-stash-gold/15461)): gold goes
into the stash over 25,000 carried, and comes out of the shared pages only when the rest is short.
- *The mercenary* (`TownNpcSet.Reviver`, `MercenaryDeathRecord`, `MercenaryTender`). Tyrael brings him back in Act 4
([Maxroll](https://maxroll.gg/d2/resources/mercenary)); his death is remembered over a restart
(`mercenary-dead-<character>[-<difficulty>].txt`) and logged with his last life readings, the monsters round him and his last potion.
- *Selling trips* (`SellPolicy.WorthSelling`, `TownTripCheck.Selling`, `WorthATrip`). About one in five of 82 brought nothing: now
none is made unless the loot carried brings about 1,300 gold, by the median price of its quality in 886 sales (125 plain, 1,500
magic, 4,500 rare and better); for a runeword's base anything that sells will do.
(Checked again the same day:) nor for a unique or a set item, which does not come again, and the treasures she carries
go into the stash on the trip (`TownTaskNames.StoreTreasures` in `TownVisitProfile.Selling`), room made as by a sale.
- *Identifying* (`IdentifyService.ByTome`). Up to six finds are read with the tome when it has the scrolls and Cain is not within 8.
- *Rounds of the shops for bases* (`BaseHuntPatience`). A round that bought nothing is made again for the same bases after half an
hour, then an hour, up to eight; at once when a base not asked for is wanted (`base-hunt-rounds-<character>[-<difficulty>].txt`).
- *A drop* is clicked once the cast of her teleport is over, and again at once when she stands idle (`LootCollector`).
- *The panel* names each step of a visit (`TownTaskWords`, `TownStep.Doing`).
- *Times in the log* (`SpentTime`, `IdleTotals`, `PhaseTimes`). A "Slow" line tells its own time and names the fights and trips
inside it apart; every ten minutes of idling one line adds the idle stretches up by cause; each new game and each arrival in an
area tells its phases.

**The fixes above checked again (2026-12-14, `behaviour:` commit)**

- *A quest's weapon over a new game* (`EquipmentService.ForgetGame`). The unit id is forgotten, not that a weapon of hers is owed:
with the id gone nothing asked for it, and she would have fought on with Khalim's Will or the hammer in her hand.
- *Her mercenary out of sight* (`MercenaryBossFight`). He is taken for dead when his body is seen, or after three seconds without
him: he comes after her a moment later than her hop.
- *His death record* (`MercenaryDeathRecord`). Only a death is believed: one who died in the field before a restart reads alive in it.
- *Rounds of the shops* (`BaseHuntPatience`). All that was asked for since the last purchase is kept, so two lists taking turns are
not new each time.
