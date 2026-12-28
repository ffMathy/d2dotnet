# D2Dotnet design

D2Dotnet is a .NET library for Diablo II: Resurrected. It reads the game's files and generates its maps, reads a running
game, and plays it. This page shows how it is put together, one picture per idea, then the decisions behind it.

Every underlined box in these diagrams is a link: to the page that explains it, or to the type in the API reference.

## The packages

Facts at the bottom, playing above them, and your bot on top. Take only what you need: the core package alone reads files,
maps, memory and saves.

```mermaid
flowchart TB
    BOT["Your bot, or the SampleBot"]
    DI["D2Dotnet.Extensions.DependencyInjection<br/>registers it all, one scope per game"]
    AUTO["D2Dotnet.Automation<br/>plays: goals, quests, fights, survival, town"]
    OV["D2Dotnet.Overlay<br/>shows what the character does, and the minimap"]
    WIN["D2Dotnet.Automation.Windows<br/>finds, hooks and clicks the game's window"]
    CORE["D2Dotnet<br/>files, maps, memory: facts, no dependencies"]
    GAME[("Diablo II: Resurrected")]
    BOT --> DI
    BOT --> OV
    DI --> AUTO
    OV --> AUTO
    WIN -- implements the input of --> AUTO
    AUTO --> CORE
    CORE -- reads --> GAME
    WIN -- plays --> GAME
    click BOT "samplebot/README.html" "The SampleBot"
    click DI "explanation/scopes-and-state.html" "Scopes and state"
    click AUTO "explanation/layers.html" "The layers"
    click OV "overlay.html" "The overlay and the minimap"
    click WIN "api/D2Dotnet.Automation.Windows.html" "The Windows package"
    click CORE "#the-core-library" "The core library"
```

[The layers](explanation/layers.md#the-whole-system) has the whole system in one diagram.

## The core library

Three sources of facts: your install, the running game, and the save files.

```mermaid
flowchart TB
    INSTALL[("Your install")] --> FP["IGameFileProvider<br/>CASC or a folder"]
    FP --> GI["GameInstall"]
    GI --> DB["GameDatabase<br/>tables and names"]
    DB --> MG["MapGenerator"]
    MG --> ACT["GeneratedAct<br/>levels, exits, shrines"]
    ACT --> GRID["MapGrid<br/>paths"]
    PROC[("The running game")] --> PM["IProcessMemory"]
    PM --> RD["GameReader"]
    DB --> RD
    RD --> SNAP["GameSnapshot<br/>player, monsters, items"]
    RD -- its seed --> MG
    SAVE[("Save files")] --> SC["SavedCharacters"]
    click FP "game-files/README.html" "Game files"
    click GI "game-files/README.html" "Game files"
    click DB "api/D2Dotnet.Data.GameDatabase.html" "GameDatabase"
    click MG "maps.html" "Maps"
    click ACT "maps.html" "Maps"
    click GRID "api/D2Dotnet.Maps.MapGrid.html" "MapGrid"
    click PM "api/D2Dotnet.Memory.IProcessMemory.html" "IProcessMemory"
    click RD "memory.html" "A running game"
    click SNAP "api/D2Dotnet.Game.GameSnapshot.html" "GameSnapshot"
    click SC "save-files.html" "Save files"
```

More in [Maps](maps.md), [A running game](memory.md), [Game files](../src/D2Dotnet/Files/README.md) and [Save files](save-files.md).

## The layers of the automation

Each layer uses the ones below it and never the ones above. Almost every box is a *role*: an interface with a default you
can [replace](explanation/layers.md#roles).

```mermaid
flowchart TB
    subgraph GOALS["Goals: what the character is after"]
        direction LR
        GR["GoalRunner"] ~~~ GO["IGoal"] ~~~ SEL["IActivitySelector"]
    end
    subgraph ACTIVITIES["Activities: one thing to do"]
        direction LR
        QU["QuestActivity"] ~~~ TR["TownRoutine"] ~~~ LV["LevellingActivity"] ~~~ FA["GoldFarmRun"]
    end
    subgraph ACTIONS["Actions: how it is done"]
        direction LR
        WA["IWalker"] ~~~ FI["FightEngine"] ~~~ SU["ISurvivalPolicy"] ~~~ SH["StashService"]
    end
    subgraph STEPS["Steps: one click, key or cast"]
        direction LR
        TA["IUnitTargeter"] ~~~ CA["ISkillCaster"] ~~~ IN["IGameInput"]
    end
    subgraph WORLD["World: the game as read"]
        direction LR
        ST["IGameState"] ~~~ CL["IGameClock"] ~~~ HB["IHeartbeat"]
    end
    PR["CharacterProfile<br/>the class, as data"]
    GOALS --> ACTIVITIES --> ACTIONS --> STEPS --> WORLD
    ACTIONS -. asks .-> PR
    click GR "api/D2Dotnet.Automation.Goals.GoalRunner.html" "GoalRunner"
    click GO "api/D2Dotnet.Automation.Goals.IGoal.html" "IGoal"
    click SEL "api/D2Dotnet.Automation.Goals.IActivitySelector.html" "IActivitySelector"
    click QU "how-to/quest.html" "Write a quest"
    click TR "how-to/town-task.html" "Add a town task"
    click LV "api/D2Dotnet.Automation.Activities.LevellingActivity.html" "LevellingActivity"
    click FA "api/D2Dotnet.Automation.Farming.GoldFarmRun.html" "GoldFarmRun"
    click WA "api/D2Dotnet.Automation.Navigation.IWalker.html" "IWalker"
    click FI "how-to/attack-strategy.html" "How a fight chooses"
    click SU "api/D2Dotnet.Automation.Survival.ISurvivalPolicy.html" "ISurvivalPolicy"
    click SH "api/D2Dotnet.Automation.Town.StashService.html" "StashService"
    click TA "api/D2Dotnet.Automation.Steps.IUnitTargeter.html" "IUnitTargeter"
    click CA "api/D2Dotnet.Automation.Steps.ISkillCaster.html" "ISkillCaster"
    click IN "api/D2Dotnet.Automation.Steps.IGameInput.html" "IGameInput"
    click ST "api/D2Dotnet.Automation.World.IGameState.html" "IGameState"
    click CL "api/D2Dotnet.Automation.World.IGameClock.html" "IGameClock"
    click HB "explanation/safe-points-and-interrupts.html" "Safe points and interrupts"
    click PR "how-to/class-profile.html" "Write a class profile"
```

More in [The layers](explanation/layers.md).

## How a run goes

One thing happens at a time. The bot looks up at every safe point, and what cannot wait ends the activity, which begins again
from wherever the character is then.

```mermaid
flowchart TB
    CHOOSE["GoalRunner<br/>chooses the next activity"] --> RUN["The activity runs<br/>walks, fights, talks"]
    RUN --> WAIT["Every read and every wait<br/>is a safe point"]
    WAIT --> BEAT["IHeartbeat<br/>runs its guards"]
    BEAT -- nothing wrong --> RUN
    BEAT -- a guard throws --> INT["AutomationInterruptedException"]
    RUN -- too hurt, too full --> UP["IFieldUpkeep<br/>asks the survival policy"]
    UP -- drinks --> RUN
    UP -- leaves --> INT
    INT --> HAND["IInterruptHandler<br/>the first that claims it"]
    HAND -- to town, a new game, or back to life --> CHOOSE
    RUN -- done --> CHOOSE
    click CHOOSE "api/D2Dotnet.Automation.Goals.GoalRunner.html" "GoalRunner"
    click RUN "api/D2Dotnet.Automation.Activities.IActivity.html" "IActivity"
    click WAIT "explanation/safe-points-and-interrupts.html#safe-points" "Safe points"
    click BEAT "api/D2Dotnet.Automation.World.IHeartbeat.html" "IHeartbeat"
    click INT "explanation/safe-points-and-interrupts.html#interrupts" "Interrupts"
    click UP "explanation/safe-points-and-interrupts.html#their-life" "Their life"
    click HAND "api/D2Dotnet.Automation.Goals.IInterruptHandler.html" "IInterruptHandler"
```

More in [Safe points and interrupts](explanation/safe-points-and-interrupts.md).

## One round of a fight

A fight is a list of tactics, the most urgent first. Each round the first with an answer acts, once, and the round after looks
again.

```mermaid
flowchart TB
    LOOK["IGameState<br/>monsters and character"] --> TACTIC["IFightTactic<br/>the first with an answer"]
    TACTIC --> SAFE["Get clear<br/>ISurvivalPolicy, IPositioning"]
    TACTIC --> BUFF["IBuffStrategy<br/>keep the armour up"]
    TACTIC --> TARGET["ITargetSelector<br/>whom"]
    TARGET --> ATTACK["IAttackStrategy<br/>with what, from where"]
    SAFE --> ACT["ISkillCaster and IMobility<br/>one cast or one move"]
    BUFF --> ACT
    ATTACK --> ACT
    ACT -- the next round --> LOOK
    BOSS["IBossTactic<br/>how one boss is fought"] -. plans a boss's fight around the rounds .-> LOOK
    PROFILE["CharacterProfile"] -. skills and distances .-> ATTACK
    click LOOK "api/D2Dotnet.Automation.World.IGameState.html" "IGameState"
    click TACTIC "api/D2Dotnet.Automation.Combat.IFightTactic.html" "IFightTactic"
    click SAFE "api/D2Dotnet.Automation.Combat.IPositioning.html" "IPositioning"
    click BUFF "api/D2Dotnet.Automation.Combat.IBuffStrategy.html" "IBuffStrategy"
    click TARGET "api/D2Dotnet.Automation.Combat.ITargetSelector.html" "ITargetSelector"
    click ATTACK "how-to/attack-strategy.html" "Write an attack strategy"
    click ACT "api/D2Dotnet.Automation.Steps.ISkillCaster.html" "ISkillCaster"
    click BOSS "how-to/boss-tactic.html" "Write a boss tactic"
    click PROFILE "how-to/class-profile.html" "Write a class profile"
```

More in [How the character plays](explanation/how-the-character-plays.md), [Write an attack strategy](how-to/attack-strategy.md) and
[Write a boss tactic](how-to/boss-tactic.md).

## One click

The mouse and the keyboard stay yours. A click is a message to the game's window, and the unit it is meant for is named in the
game's memory, so it lands wherever the cursor is.

```mermaid
flowchart TB
    WANT["An action wants a unit<br/>a monster, a door, an item"] --> AIM["MemoryUnitTargeter<br/>names it as the unit under the cursor"]
    AIM --> SEND["WindowMessageInput<br/>sends the click to the window"]
    SEND --> HOOK["InputHook<br/>answers where the cursor is"]
    HOOK --> GAME[("The game")]
    GAME --> READ["GameReader<br/>reads what came of it"]
    READ --> WANT
    click WANT "api/D2Dotnet.Automation.Steps.IUnitTargeter.html" "IUnitTargeter"
    click AIM "api/D2Dotnet.Automation.Windows.MemoryUnitTargeter.html" "MemoryUnitTargeter"
    click SEND "api/D2Dotnet.Automation.Windows.WindowMessageInput.html" "WindowMessageInput"
    click HOOK "api/D2Dotnet.Automation.Windows.InputHook.html" "InputHook"
    click READ "memory.html" "A running game"
```

## What lives how long

```mermaid
flowchart TB
    subgraph PROCESS["The process: one service provider"]
        ROLES["The roles, and what they learned"]
        subgraph GAME["One game: a GameScope"]
            PROF["CharacterProfile<br/>class, difficulty, name"]
            subgraph CALL["One call"]
                WS["WalkSession, FightSession"]
            end
        end
    end
    SAVE[("The game's memory<br/>quests, waypoints, mercenary")]
    SAVE -- "read again at every start" --> ROLES
    click ROLES "explanation/scopes-and-state.html#the-process" "The process"
    click PROF "explanation/scopes-and-state.html#the-game" "The game"
    click WS "explanation/scopes-and-state.html#one-call" "One call"
    click SAVE "explanation/scopes-and-state.html#a-restart" "A restart"
```

More in [Scopes and state](explanation/scopes-and-state.md).

## Decisions

1. **One core library with no dependencies, plus opt-in automation packages.** The facts are one assembly, `D2Dotnet`,
   with no third-party dependencies: every part of it needs the same IDs, the same excel tables and the same file access.
   Playing the game is opt-in, in packages beside it. No package references `Microsoft.Extensions.Hosting`; only the
   sample program, `src/SampleBot`, does. A package's public surface is tracked in its
   `PublicAPI.Shipped.txt`/`PublicAPI.Unshipped.txt`.

2. **One vocabulary.** Each game concept has exactly one type, in the root namespace `D2Dotnet`: `AreaId` (the Levels.txt
   row id), `Difficulty`, `ActId`, `Point`, `Rect`, and the ID enums of monsters, objects, items, skills, stats, states
   and quests. ID enums are committed code because they are identifiers. Everything descriptive (names, sizes, codes,
   stats) is read from the game.

3. **Game data comes from the user's install, never from this repository.** `IGameFileProvider` has two implementations, a
   CASC install and an extracted folder, and `GameFiles.Open(path)` picks one. `GameDatabase` holds the strongly typed
   tables, each loaded the first time it is used, and `Localization` reads the JSON string tables.

4. **Maps are a small public surface over an internal engine.** `MapGenerator`, `GeneratedAct`, `MapLevel` and
   `CollisionMap` are public and keyed by `AreaId`; the DRLG engine, a port of libd2's, is `internal`, and oracle tests hold
   it bit-exact against libd2.

5. **Reading a running game is idiomatic .NET.** `D2Dotnet.Memory` reads the process; the model lives in `D2Dotnet.Game`.
   Lookups return `null` or use `TryGet`, and numbers use the width the game stores. The memory layout facts (offsets,
   patterns, pointer chains) are d2go's: they describe the game. Win32 stays behind `IProcessMemory`.

6. **Modern .NET.** Nullable reference types; AOT-compatible and trimming-safe; spans for parsing, immutable records for
   data, frozen tables; thread-safe readers; `IDisposable` for anything that holds a handle or a file; XML docs on every
   public member.

7. **Small, discoverable entry points.**
   ```csharp
   using var game = GameInstall.Open(@"C:\Program Files (x86)\Diablo II Resurrected");
   var act = game.Maps.Generate(seed: 0x1234, Difficulty.Hell, ActId.Act2);
   var name = game.Data.Localization[act.Levels[0].Id];

   using var process = GameProcess.Attach();          // Windows, running D2R
   var reader = new GameReader(process, game.Data);
   GameSnapshot snapshot = reader.ReadSnapshot();
   ```

## Layout

```
src/D2Dotnet/                 the core library (no third-party dependencies)
    *.cs                      shared vocabulary: AreaId, Difficulty, ActId, Point, Rect, ID enums
    Files/                    IGameFileProvider, CASC, folder provider, GameFiles, GameInstall
    Data/                     excel reader, GameDatabase and typed tables, Localization
    Maps/                     MapGenerator and model (public); Maps/Engine/ (internal DRLG); Maps/Formats/ (DS1, DT1)
    Game/                     snapshot model of a running game
    Memory/                   IProcessMemory, WindowsProcessMemory, GameProcess, GameReader
src/D2Dotnet.Automation/      the automation layers, roles, profiles and quests (opt-in package, OS-neutral)
src/D2Dotnet.Automation.Windows/
                              Win32 input: window messages, the input hook, memory targeting (opt-in package)
src/D2Dotnet.Extensions.DependencyInjection/
                              AddD2Dotnet, AddD2Automation and the other registrations (opt-in package)
src/D2Dotnet.Overlay/         the panel over the game: what the character does and why; the minimap (opt-in package)
src/D2Dotnet.Tools/           the diagnostic commands, run from the repository (dotnet run --project src/D2Dotnet.Tools)
src/SampleBot/                the sample program: the composition root of the packages above
tests/D2Dotnet.Tests/         library tests (files, data, maps, game, memory), oracles included
tests/D2Dotnet.Automation.Tests/
                              the automation's tests that need no Windows (Linux CI too), and the golden files
tests/D2Dotnet.Automation.Windows.Tests/
                              golden tests over the whole provider, the class profiles, the input, the overlay, the tools
tests/SampleBot.Tests/        the SampleBot's own options, host, choices and goal
tests/Fixtures.targets        downloads the pinned libd2 and d2go sources into .cache/ for the oracle tests
analyzers/D2Dotnet.Analyzers/ bans real input (D2D0001) in every project
docs/                         the documentation site (DocFX): the articles, and docs/samples, their compiled code
docs/design.md                this page
```
