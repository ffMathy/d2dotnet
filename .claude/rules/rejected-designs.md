---
paths:
  - "src/**"
  - "tests/**"
---

# Designs weighed and turned down: don't bring them back

Each was proposed and rejected for the reason given; a change that wants one back changes this rule first, with a new
reason.

- **A parallel reflex thread or a second input writer.** One flow sends input; the survival watch acts beside it only while
  the flow has not beaten for 100 ms, and only with a belt key or the game's menu (`flow-and-interrupts.md`).
- **Reactions inside a read** (`IGameState.Refresh()` that drinks, throws, screenshots): reads are pure; reactions are the
  heartbeat's guards at named safe points.
- **Nested DI lifetimes or an activity scope**: one game scope of their context and profile only; character state in a
  singleton; per-call state as plain objects.
- **Files of what the bot learned** (`IPersistentStore`, typed stores, a file of offsets per build; dropped 28 December 2026 at the
  user's word): what the game knows was kept a second time and could disagree with it; it is read from the game's memory instead,
  and the rest is learned anew at each start (`architecture.md`).
- **A utility AI to pick the next activity**: one `IActivitySelector`, `PriorityActivitySelector`, the only one built.
- **Screen search for a unit while the hook is in**: `ScreenSearchTargeter` only without a hook (`input.md`).
- **`AppliesTo(CombatStyle)`**: too coarse; a role applies to a `CharacterProfile`.
- **An interface per role sketch** (about 50, several with one implementation): an interface only where it earns one
  (`architecture.md`); the sketched ones that stayed classes are in `roles-and-registration.md`.
- **Exceptions replaced by result codes for interrupts**: hundreds of fixes are written around throwing them from deep
  inside walks and fights; they stay exceptions, never swallowed (`NoSwallowedInterruptsTests`).
- **The god class under another name, or an `InternalsVisibleTo` bridge into the SampleBot**: the library's types are public
  behind role interfaces; nothing reaches into the SampleBot.
- **Caching reads across calls on evidence of the idle log alone**: the read generation moves on every clock wait, so a
  cached read is never older than the last input or pause.
- **Routines as `IAsyncEnumerable` of marks** (supervisor 7.4, 17 December 2026): 366 loops that only passed marks up, a
  `StrongBox` for every result, no `catch`, every role twice. Replaced by awaited checkpoints, and those in turn are being
  replaced by commands (`actions-as-commands.md`).
- **One command for everything, tactics included**: the fight's tactics run every tick and stay strategy roles; a bus per
  tick buys nothing.
- **A mediator-agnostic layer over the bus** (our own `ICommands`, `SendOr`/`SendOrDo` with a run-without-a-bus
  fallback, a wrapper of Wolverine's runtime): the user, 18 December 2026, "We don't want to be mediator agnostic. It's
  okay to depend on wolverines direct types." The library sends with Wolverine's `IMessageBus`; tests use the real bus.
- **A service class whose action methods only send a command** (`TownHealer.HealInTownAsync` sending `HealInTown`): the
  command is the action; the class added nothing (the user, 18 December 2026: "What does it add?").
- **Unsummon at the character's own Bone Wall or Bone Prison in the way** (the user's idea, built and tried live on 31 December 2026):
  the game refuses it. Six casts at a piece of bone never began (the character stayed in mode 1), and the same click with the same
  skill at the Clay Golem a second later cast at once and took it away (run4597 14:45:38). Unsummon takes only pets, and the bones
  have no pet type in monstats.txt. They are walked round, fought over, or waited for.
- **A staff of Teleport's charges filled by the smith** (built and tried live on 2 January 2027): "You do not have enough gold for
  that" with 78,888 gold for 40 of 45 charges, where the staff itself cost 13,268 (run4660 09:11:42). A spent one is replaced when
  a shop has another, as a wand is.
- **Rounds of the towns for a staff of Teleport** (played on 2 January 2027): one magic staff in some 270 has it, so some 15 minutes
  of new games for one on the average, for charges used at some fifteen places in five hours. One seen by chance is bought.
