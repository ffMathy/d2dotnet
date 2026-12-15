# 2. Principles

1. **Layers with one rule.** L1 World, L2 Steps, L3 Actions, L4 Activities, L5 Goals. A layer may use only the
   layers below it, plus the cross-cutting namespaces (`Characters`, `Diagnostics`, `Persistence`), which depend on
   nothing above L1. `LayeringTests` checks the `using` directives of each folder the way `NoRealInputTests` checks
   input APIs.
2. **Reads have no side effects.** `IGameState` only reads. Anything that reacts to what was read (the End key,
   death, area arrival, the stuck watchdog, potions) runs in `IHeartbeat.Beat()`, a call with its own name made at
   named safe points. Today `Bot.Player()` (Bot.cs:104-128) hides those reactions inside a read. That coupling goes,
   with its behaviour unchanged.
3. **One wait primitive.** Every wait is an `IGameClock` call: `Sleep`, `DelayAsync` or `UntilAsync`. It measures
   itself and logs Idle and Slow lines over 200 ms, so the .claude/rules delay rule is visible in the log and testable
   with `FakeTimeProvider`. `Thread.Sleep` and a bare `Task.Delay` are banned in the automation projects by
   `BannedApiAnalyzers`. The same ban holds `SetCursorPos`, `SendInput`, `mouse_event`, `keybd_event`,
   `SetForegroundWindow` and `SetFocus` (as P/Invokes, through the repository's own analyzer and
   `analyzers/rules/BannedNativeImports.txt`, stage 4), which complements `NoRealInputTests` at compile time.
4. **One input writer.** The bot thread is the only code that sends input. Reflexes (potions) run at safe points on
   that thread, never on a parallel thread. That keeps today's proven timing and the hook's single Shift and hover
   state.
5. **Units are targeted through memory.** `IUnitTargeter.InteractAsync` writes the unit into the game's
   hovered-unit record while the click goes (today `ClickTargets.Interact`). `ScreenSearchTargeter` is registered
   only when no hook is installed. With the hook in, nothing searches the screen for a unit.
6. **An interface only where it earns one.** A type becomes an interface when (a) it differs by class or build,
   (b) a user is expected to swap it, or (c) it already has two implementations. Otherwise it is a sealed class,
   tuned through an options record where a number is worth tuning (`RetreatOptions`, `ArrivalOptions`, `TeleportOptions`...). This
   keeps the vocabulary to the roles of [section 5](strategy-interfaces.md) and the small ones a lower layer asks a higher one
   by (section 3.2), each with a reason to exist.
7. **Class is data plus small roles, never a subclass.** A `CharacterProfile` record (skill table, combat style,
   buffs, summons, build plan, mercenary plan, belt layout, gear weights, survival overrides) is read by the
   default roles. Code is written only for mechanics a table cannot express: Meteor tactics, hammer angles, trap
   placement, Warlock demons.
8. **Defaults are today's tuned numbers.** Every threshold the SampleBot learned from a death or a stall (the leave
   levels 25/40/50, the 70% act-boss retreat, kite 40/10/20/6/3, the teleport reach 40/34) becomes a library
   default in an options record, with the comment that explains it. The Sorceress profile reproduces today's
   tables exactly; golden tests prove it.
9. **Move first, reshape second.** Code moves verbatim with its comments. A behaviour change is never part of a
   move. It is its own commit, prefixed `behaviour:`, with its own live proof. A rewritten decision runs in shadow
   mode first: it logs what it would have done beside what the old code did, and it takes over only after a run
   in which they agree.
10. **Explicit lifetimes, no mutable statics.** Every piece of state is a process singleton, character state
    (persisted), the game's (kept by a singleton and cleared by the `IGameLifecycleHandler`s on entering a new game;
    only her `CharacterContext` and profile are in a DI scope per game) or local to one call (a plain object such as
    `WalkSession`).
    `NoMutableStaticsTests` fails the build on a static field that is not readonly, or a static readonly field of a
    mutable collection type or with a mutable collection behind a read-only interface.
11. **Interrupts stay exceptions, and are never swallowed.** `LowLife`, `NeedTown`, `TooDangerous`, `Died`, `Stuck`
    and `Stopped` become the public `AutomationInterruptedException` family. Hundreds of fixes are written around
    throwing them from deep inside walks and fights. `NoSwallowedInterruptsTests` scans the automation sources: any
    `catch (Exception` must carry `when (e is not AutomationInterruptedException)`. Only `IInterruptHandler`s catch
    them.
12. **Observability through events.** Library code never takes a screenshot or draws on the overlay. It publishes
    typed events (`AreaEntered`, `ActivityStarted`, `CharacterDied`, `CharacterStuck`, `LogWritten`, and `KeyMoment` for
    what is worth a picture: a boss found or killed, a quest done). `ProofTrail`, the overlay and the log subscribe. Every activity choice and every town task
    carries a reason string in plain words, for the panel and the log (.claude/rules: name things as a player would,
    never a coordinate or an id).
