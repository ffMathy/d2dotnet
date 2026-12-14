# 1. Goals

| # | Goal | Measured by |
|---|------|-------------|
| G1 | **High reuse, patterns where they fit.** One home for each piece of knowledge. | The map's 14 cross-file duplications each collapse to one type: 7 copies of teleport-else-walk, 4 copies of grid fitting, 5 NPC tables, 2 potion paths, 6 new-game paths, 3 skill-bind lists, 7 caster predicates that disagree, and about 12 ad hoc files. |
| G2 | **Easy to understand.** A newcomer learns one picture. | Five layers and one rule: a layer calls only the layers below it. The folder tree is the architecture. No file of the automation, the overlay, the tools or the bot over 800 lines (`FileSizeTests`); the core library's map engine is a line-for-line port, kept as its source is. |
| G3 | **The library holds the HOW, the bot the WHAT.** | The SampleBot is under 400 lines: its composition root, its options and two small activities. Everything the map tags `kind: capability` is in the library. |
| G4 | **Idiomatic .NET DI.** Users inject their own strategies. | `services.AddD2Automation()` registers every default with `TryAdd`/`TryAddEnumerable`, so a user's registration wins. Async APIs take `CancellationToken` last. Waits go through `TimeProvider`; logs through `ILogger<T>`. |
| G5 | **Any character class**, the Warlock included. | One `CharacterProfile` record per build, with profiles for all 8 classes. A class nobody wrote a profile for still plays through `GenericProfile`. No `CharacterClass.Sorceress` test survives outside `Profiles/Sorceress.cs`. |
| G6 | **A docs site and a show-first README.** | DocFX on GitHub Pages; the README opens with a 15-line sample and a full mermaid diagram. |
| G7 | **The bot keeps playing throughout.** | Every migration stage ends with a building solution and a live `--trail` run, with screenshots, of the behaviour the stage touched. The comments that record hundreds of hard-won fixes move with their code. |

Non-goals: online play, a NIP pickit as the default (`KeepPolicy` is a class tuned by what it is
made with), and a utility AI that picks the next activity (one's own `IActivitySelector` may be one).
