# Working on d2dotnet

## Every instruction becomes a task

Whatever the user asks, put it on the task list before starting on it, so nothing is forgotten when many things are
asked at once:

- One task for each separate instruction, also when several come in one message, when one is only an observation of
  something wrong ("it waited too long at the waypoint"), and when one arrives in the middle of other work.
- New instructions are added to the list; they never replace what is still open on it. Replacing the list, handing work
  to an agent or a summary of the conversation carries every open task over.
- A task is done only when it is done and checked. Work handed to an agent stays open until its result has been checked.
- The list always shows the truth: a task is marked in progress when work on it starts and completed the moment it is done
  and checked, not later in a batch. One that waits for an agent or a live check says so. Never completed early, never
  left open once done.
- Before ending a turn, go through the user's messages and the list: each instruction is done, still open on the list, or
  the user has been told why it is not being done.

## Game knowledge: read online guides first

Before deciding or building any rule about the game (gear, crafting, runewords, builds, farming, tactics, prices), read
current online guides for this version of it, more than one, and check their numbers against the game's own tables. Never
decide from memory. Name the sources beside the rule or in the commit.

## Every improvement is general: all classes, all builds

An improvement asked for or found with one character (leading a moving target, dodging, potions, positions, gear, crafting)
is always built for every class and build it could apply to:

- Put it in the shared service or engine, driven by the game's tables (missile speeds, delays, radii, elements, item
  types) and by the character's profile; never by a check on one class, or numbers of one skill in the code.
- What truly differs per class or build goes into its profile as data, or into a small strategy behind a shared interface.
- When the architecture cannot carry it generally, extend the architecture first. If something can only ever apply to one
  build, say why beside it.
- Test it with at least one other class or build than the one it was found with.

## Learn by doing: try it live first

Favour trying a change in the running game over writing tests and verifying it beforehand. The game is the real test:

- Once a change builds and its own nearest tests pass, swap it in and watch it play. Don't hold it back for new tests,
  replays or the full suite first; a wrong change shows itself in the next minutes of play and is fixed then.
- Write tests after a behaviour has proven itself live, to keep it, not to predict it.
- The full suite still runs before the work is called finished, and a change must never stop the bot from running.

## Testing the SampleBot live: prove it with screenshots

When the SampleBot is tested against the running game (a boss such as Blood Raven, a quest, town chores, any claim
of progress), prove it with pictures, not only log lines:

- Run the bot with `--trail`. It saves a JPEG screenshot every 3 seconds and one at each key moment (arrival in an area,
  quest start and done, a boss or summoner found, fought and killed, a death, talking to a quest giver) in its own
  folder under `%LOCALAPPDATA%\D2Dotnet\screenshots\trail\<run>`. Trails older than two days are deleted, and all screenshots stay within 1 GB (the oldest go first).
- Look at the pictures yourself, and check that they show what the log claims.
- Show the relevant screenshots to the user **along the way**, as the run goes (start, mid-fight, the kill, the quest
  done, anything that went wrong), not only at the end. Send a few telling ones, not all of them.

## Operating the bot: stop and fix every issue, at its root

While the bot runs, every problem it shows is yours to fix there and then, not to note and watch go by: a stop, a
death, a loop, a quest not counted as done, a retreat that should not happen, an item kept or sold wrongly, an idle
stretch, a wrong log line. Stop what you are doing, find why it happened, fix it, swap the fix in, and check it live.

- Fix the root cause, not the symptom. Ask why until the answer is the actual defect (a wrong map, a misread flag, a
  rule that misses a case), and fix that. A retry, a longer wait or a bigger limit is not a fix unless the cause
  really is timing; a fallback that hides the failure is not a fix at all.
- Prove the cause before fixing it: the log, the screenshots, the game's memory or a diagnostic log line added for it.
  Never fix a guess; if the evidence is missing, add the logging first, swap it in and read it.
- Prefer the fix that holds for every case of its kind (every act, difficulty, NPC, item, level) over one for the
  case seen.
- After the fix is in, watch for the same problem again; if it comes back, the root cause was not found.

## Delays: every one over 200 ms is a bug

Whenever the bot is seen to wait, stand or hesitate longer than 200 ms (a slow click on a warp or NPC, a pause after
a teleport, a long "Idle" or "Slow" line in its log, a stretch of screenshots where nothing changes), find why and cut
it, there and then, as with any other issue: the log's Idle and Slow lines, timings added for it, the screenshots. Fix
the cause (a needless sleep, a search done again and again, a wait for something that already happened), not by
shaving a constant, and check after the swap that the delay is gone.

## The panel speaks to people

Everything the overlay shows (the step, the why, the hints) is read by a person watching: name things as a player
would ("walking to Akara", "the way into the Tower Cellar", "a Meteor on the Flayers at the next landing"), never by a
coordinate, a unit id or an internal enum dump. When code knows only a position, find what is there (an NPC, an object,
a warp and where it leads, a map preset) and name that.

## Input: never the real mouse or keyboard

The bot plays the game in the background, unfocused, while the user keeps the mouse and keyboard. All input is window
messages to the game plus the input hook in the game (it answers the game's cursor reads with the bot's aim, and blocks
the game's own `SetCursorPos`, `ClipCursor` and `SetForegroundWindow`; its guard stays on between runs). Never call
an API that moves the real pointer, injects input or takes the focus (`SetCursorPos`, `SendInput`, `mouse_event`,
`SetForegroundWindow`...): `NoRealInputTests` fails the build's tests on any. Something that seems to need the real
mouse is done through the hook instead.

Every unit she acts on (a monster, a warp, a door, a chest, an NPC, an item) is targeted through the game's memory: the
unit is written in as the game's hovered unit while the click goes (`ClickTargets.Interact`), so the click lands on it
wherever the cursor is and never misses. Never aim at a unit by screen position, or search the screen for it, when the
hook is in; a new kind of target gets the same treatment. When such a click does nothing, the cause is the game's (where
she stands, the unit's state), not the aim: find it, don't add screen searches.

## Architecture and repository

`docs/architecture.md` is the design; what every addition has to keep of it is in `.claude/rules/architecture.md`, and what
may lie in the repository's root in `.claude/rules/repository.md`. They load with the files they are about; read them before
planning a change to `src`.

## Commands

- The .NET 10 SDK is at `~/.dotnet`: `export DOTNET_ROOT=~/.dotnet && ~/.dotnet/dotnet ...`.
- Wrap every command in `timeout`. The full test suite takes about 23 minutes (the `D2Dotnet.Tests.Maps` oracles are
  slow); filter tests to what changed, for example `--filter "FullyQualifiedName!~D2Dotnet.Tests.Maps"`.
- While the bot runs, its `bin` folder is locked: build to another folder with `-o` to check that it compiles.
