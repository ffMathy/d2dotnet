---
paths:
  - "src/**"
  - "tests/**"
  - "docs/samples/**"
---

# The architecture's promises

Every addition keeps these; the other architecture rules are listed in `design.md`. A change that has to break one changes
this rule first, with the reason, in the same commit. Where a test is named, it fails the build on a breach: never weaken
the test to get code in.

## What it is for

- **The library knows HOW, the bot says WHAT**: a bot written on `D2Dotnet.Automation` states only what it wants (complete
  every quest on every difficulty, any class); the library holds the methods that do it and the roles a user replaces
  through dependency injection.
- **One home for each piece of knowledge** (no copy of teleport-else-walk, of the NPC tables, of a caster test...).
- **Easy to understand**: five layers and one rule; the folder tree is the architecture.
- **Idiomatic .NET**: `TryAdd` defaults a user's registration wins over, `CancellationToken` last, waits through
  `TimeProvider`/`IGameClock`, logs through `ILogger<T>`.
- **Any class**, the Warlock included, through one `CharacterProfile` per build (`class-profiles.md`).
- **The bot keeps playing throughout**: every change ends with a building solution and the bot playing.
- Not goals: online play; a NIP pickit as the default; a utility AI that picks the next activity (one's own
  `IActivitySelector` may be one).

## Where code goes

- The library knows **HOW**, the bot says **WHAT**. A method that does something in the game belongs to
  `D2Dotnet.Automation`; `src/SampleBot` holds only its goal, its options and its composition root.
- Five layers, and a layer uses only those below it (`LayeringTests`): World (L1), Steps (L2), Actions (L3: Movement,
  Navigation, Interaction, Combat, Survival, Town, Items, Session, Build), Activities with Quests and Farming (L4),
  Goals (L5). `Characters`, `Diagnostics` and `Learned` are for all and use nothing above L1.
- A lower layer that needs something of a higher one asks through a small role interface in its own layer, which the
  higher one implements. Never an upward `using`, never an exception in the test.
- `src/D2Dotnet` holds facts only: the game's data, memory, maps and pure rules; no third-party dependency, no input.
- Win32 and WinForms only in `D2Dotnet.Automation.Windows`, `D2Dotnet.Overlay` and `D2Dotnet.Tools`;
  `D2Dotnet.Automation` builds and tests on Linux.
- One home for each piece of knowledge. Look for the type that has it before writing it again; derive what the game's
  tables say (names, stats, skills, layouts) from the tables, not from a list typed by hand.
- No duplicate code, and no two answers to one question. When two places decide the same thing (is this item better,
  is the character in danger, is this monster in reach), both ask one shared abstraction; never write a second version of the
  logic beside the first, even a simpler one. Before adding a rule, find every place that already decides it and make
  them one. (The keep rule and the outfit planner once judged the same ring apart and disagreed: the character kept rings the character
  would never wear.)
- No limit on a file's lines, anywhere (the user, 19 December 2026: "No file should have line limits. That's ridiculous"):
  a file is split when it holds two things, never by its length.

## Interfaces, strategies and classes

- A type is an interface only when it differs by class or build, when a user is expected to swap it, or when it has two
  implementations. Anything else is a sealed class, with an options record where a number is worth tuning.
- Everything is wired through dependency injection, and the library registers its defaults with `TryAdd`, so a user's
  registration wins. A new role is registered and covered by `RoleRegistrationTests`. No service locator, no `new` of a
  role inside another.
- Any character class. Class is data (`CharacterProfile`) plus small roles, never a subclass and never
  `if (class == Sorceress)` outside that class's profile. A new rule works for every class, act, difficulty and element,
  or says in its options whom it is for.
- Tuned numbers are defaults in an options record, or a constant beside its rule, with the comment that says what they
  were learned from.
- A public interface that shipped never gains a member: a new capability is a new interface. The public API is written
  down in `PublicAPI.*.txt`.
- One context parameter for a role's method; async methods return `Task` or `ValueTask` and take the
  `CancellationToken` last. Decisions (what to shoot, drink, buy) are pure and synchronous, apart from the code that acts
  on them, so they can be tested alone.

## How it runs

- Reading has no side effect: `IGameState` only reads. What reacts to a read runs in the heartbeat's guards, at named safe
  points.
- Every wait goes through `IGameClock` (`OneWaitPrimitiveTests`), which measures it. Async all the way: no blocking on a
  task. Wait for the thing itself ("until the panel is open"), not for a time.
- One writer of input at a time: the bot's own flow, and beside it only the survival watch (a belt key, the game's menu for
  a flight) while the flow has not beaten for 100 ms. Every send goes whole through `InstrumentedGameInput`'s lock; no other
  thread sends. The one exception is a key that needs no aim (a belt's potion, `IKeysBeside`): it goes beside the lock and
  waits only for a Shift-held click to end, as a player drinks while casting. Units are targeted through memory.
- Interrupts (`LowLife`, `NeedTown`, `Died`, `Stuck`...) are exceptions of the `AutomationInterruptedException` family. Only
  an `IInterruptHandler` catches them; a broad catch carries `when (e is not AutomationInterruptedException)`.
- No mutable static (`NoMutableStaticsTests`). Each piece of state is the process's, the character's (kept while the
  bot runs), one game's or one call's. What holds for one game only, unit ids above all, is cleared by an
  `IGameLifecycleHandler` when a new one is entered.
- The library publishes events and reasons in a player's words; it never takes a picture or draws. The overlay, the
  proof trail and the log subscribe. Typed events through `IAutomationEvents` (`AreaEntered`, `ActivityStarted`,
  `CharacterDied`, `CharacterStuck`, `LogWritten`, and `KeyMoment` for what is worth a picture: a boss found or killed, a
  quest done); what the character does and why through `IActivityReporter` (`Step`, `Where`, `Because`). Every activity choice and
  town task carries a reason in plain words.
- Nothing is persisted (the user, 28 December 2026: "Remove all persistence. I want to read everything from the game
  memory. If not possible, just keep it in the current memory of the process, and allow it to reset on reboot.";
  "Screenshots and logs are okay though"). What the bot must know of a character is read from the game's memory, also of
  the difficulties not played (`GameReader.ReadSave`: the exact image of the save the game holds ready). What the game does
  not hold (the bot's own experience) lives in the process's memory (`Learned`, or the service whose state it is) and is
  begun anew at a start. No store, no settings file, no cache on disk; the only files written are the screenshots, the
  recordings and the logs. (Before, typed stores over `IPersistentStore` kept some 60 files.)

## Changing it

- A rewritten decision runs in shadow mode first where it can: it logs what it would have done beside what the old code
  did, and takes over after a run in which they agree.
- Moving code and changing what it does are separate commits; a change of behaviour is prefixed `behaviour:` and has its own
  proof (a test, and a live run with pictures where the game decides).
- A pure decision is pinned by a golden test over recorded moments. A golden file changes only on purpose: say in the
  commit which lines and why.
- Tests that need the game's files use `[GoldenFact]` or `[GoldenTheory]`, as the build server has none.
- The comments that tell which death or stall a rule comes from stay with the code when it moves.
- What a bot writer sees (a role, a goal, a fluent step) comes with its doc comment and a sample in `docs/samples`.
