# D2Dotnet

Diablo II: Resurrected for .NET. It reads the game's files, generates its maps, reads a running game, and plays it: every
quest of the five acts, with any class, in the background, while you keep your mouse and keyboard.

This is a whole bot. It enters an offline game with the character you played last and plays its quests:

```csharp
using var game = GameInstall.Open(@"C:\Program Files (x86)\Diablo II Resurrected");
using var log = new RunLog(Console.Out);
using var attached = GameAttachment.Attach(new() { InstanceName = "MyBot" }, game.Data,
    new DataFolder(DataFolder.DefaultPath()), log.Activity, log.Loggers);
if (attached is null)
    return 1; // (the console says why: another bot running, no game, no hook)

using var bot = new ServiceCollection()
    .AddRunLog(log).AddD2Dotnet(game).AddAttachedGame(attached)
    .AddSingleton(new ClockOptions { BeatOnWait = true })
    .AddD2Automation().AddCharacterProfiles().AddGameEntrance()
    .BuildServiceProvider();

if (await bot.GetRequiredService<GameEntrance>().EnterAsync(cancellationToken) is null)
    return 1;
bot.GetRequiredService<CurrentGame>().OpenGameScope();
using var safePoints = bot.GetRequiredService<IGameClock>().BeatOn(bot.GetRequiredService<WaitHeartbeat>());
await bot.GetRequiredService<QuestRunner>().RunAsync(cancellationToken: cancellationToken);
```

The project file, the `using` lines and what each step does are in [Getting started](docs/getting-started.md).

> [!NOTE]
> The automation reads and writes the game's memory, and plays offline, single player games only. Do not use it online.

## The whole system

A bot says *what* it wants; the library knows *how*. Each layer uses only the ones below it.

```mermaid
flowchart TB
    subgraph SB["SampleBot (WHAT)"]
        P["Program, GoalHost<br/>composition root"]
        G["SampleBotServices<br/>the goal: every quest of the difficulty, then the next<br/>GoldFarmRun when broke, BossRun at the Countess"]
        O["BotOptions"]
    end

    subgraph DI["D2Dotnet.Extensions.DependencyInjection"]
        ADD["AddD2Automation, AddCharacterProfiles,<br/>AddGameEntrance, AddGameWatchers, AddProofTrail"]
        SC["CurrentGame, GameScopeFactory:<br/>one GameScope per game"]
    end

    subgraph AUTO["D2Dotnet.Automation (HOW)"]
        direction TB
        AG["GameAgent: every method behind one object, for scripts"]
        subgraph L5["L5 Goals"]
            GR["QuestRunner, GoalRunner"] --> GL["IGoal, made by Goals"]
            GR --> SEL["IActivitySelector"]
            GR --> IH["IInterruptHandler chain"]
            GR --> LVL["IRequiredLevelPolicy"]
        end
        subgraph L4["L4 Activities"]
            Q["Quests, Act1 to Act5:<br/>QuestActivity, QuestSteps, the act's IBossTactic"]
            TR["TownRoutine, ITownTask"]
            LV["LevellingActivity, RespecActivity, RewardsActivity,<br/>CollectWaypointsActivity, ObtainRunewordActivity"]
            FR["Farming: GoldFarmRun, BossRun, IFundsRequests"]
        end
        subgraph L3["L3 Actions"]
            NAV["Navigation: ITraveler, IWalker, IInterjection,<br/>IStuckHandler, WarpTraveler"]
            MOV["Movement: IMobility<br/>WalkMobility, TeleportMobility, BladeWarpMobility, LeapMobility"]
            CMB["Combat: FightEngine, IFightTactic, IAttackStrategy, ITargetSelector,<br/>IPositioning, BossFighter, IBuffStrategy, ISummonStrategy"]
            SUR["Survival: ISurvivalPolicy, PotionDrinker, Retreat, DeathRecovery"]
            TWN["Town and Items: ShopService, StashService, RepairService,<br/>MercenaryService, HoradricCube, IItemEvaluator, RunewordPlanner"]
            SES["Session: GameSessionManager, GameEntrance<br/>Build: PointSpender, Interaction: NpcInteractor, LootCollector"]
        end
        subgraph L2["L2 Steps"]
            IN["IGameInput, IUnitTargeter, IInputHook"]
            SK["ISkillCaster, ISkillHotkeys"]
            PN["Panels: InventoryPanel, StashPanel, VendorPanel,<br/>WaypointPanel, CubePanel, NpcDialog"]
        end
        subgraph L1["L1 World"]
            GS["IGameState: pure reads"]
            HB["IHeartbeat, IHeartbeatGuard"]
            CK["IGameClock: every wait"]
            WG["WorldGrid, ActMapCache,<br/>IWaypointRegistry, ThreatTracker"]
        end
        CH["Characters: CharacterProfile, one per class"]
        DG["Diagnostics: IAutomationEvents, IActivityReporter,<br/>ProofTrail, Watchdog, HangProbe, IdleMonitor"]
        PS["Persistence: IPersistentStore, JsonFileStore"]
        AG --> L5
        L5 --> L4 --> L3 --> L2 --> L1
    end

    subgraph WIN["D2Dotnet.Automation.Windows"]
        GA["GameAttachment: the game found or started, and hooked"]
        HK["InputHook: hooks inside the game"]
        WM["WindowMessageInput"]
        MT["MemoryUnitTargeter, HoveredUnitOverride"]
        GW["GameWindow, ProcessMemoryWriter, ProcessTuning"]
    end

    subgraph CORE["D2Dotnet (facts, no dependencies)"]
        F["Files and Data: GameInstall, GameDatabase, Localization,<br/>TownNpcs, CubeRecipes, SkillTraits, RunewordCatalog"]
        M["Maps: MapGenerator, GeneratedAct, MapGrid"]
        R["Memory: GameProcess, GameReader, GameOffsets"]
        GM["Game: GameSnapshot, ItemGrid, MonsterTraits, GearValue"]
    end

    OV["D2Dotnet.Overlay<br/>OverlayHost, IOverlayContributor"]
    TL["D2Dotnet.Tools<br/>d2dotnet data, map, probe, re, run"]
    GAME[("Diablo II: Resurrected<br/>process and window")]

    O --> P
    P --> ADD
    P --> GA
    G --> GL
    G --> FR
    ADD -- registers --> AUTO
    SC -- picks --> CH
    CMB -. reads .-> CH
    MOV -. reads .-> CH
    DG --> OV
    IN -. implemented by .-> WIN
    GS --> R
    WG --> M
    TWN --> GM
    L1 --> CORE
    GA --> HK
    HK --> GAME
    WM --> GAME
    MT --> GAME
    R --> GAME
    TL --> WIN
    TL --> AUTO
```

## Highlights

- **Any class.** The class is read from the game, and its [profile](docs/how-to/class-profile.md) says how it fights,
  moves, spends its points and fills its belt. All eight classes have one, the Warlock included. The Fire Sorceress is the
  one proven in play; the other seven are previews.
- **Every strategy is yours to replace.** Over a hundred role interfaces, each with a default: register your own before
  `AddD2Automation` and it is the one used. Start with
  [an attack](docs/how-to/attack-strategy.md), [a boss tactic](docs/how-to/boss-tactic.md),
  [a town task](docs/how-to/town-task.md) or [a quest](docs/how-to/quest.md).
- **You keep the mouse and keyboard.** Input is window messages and a hook inside the game, which may be behind other
  windows. Units are targeted through the game's memory, so a click lands wherever the cursor is. Code that moves the real
  pointer, types or takes the focus does not compile here.
- **It recovers.** Low life, a death, a blocked way or an errand in town interrupts what she does at
  [a safe point](docs/explanation/safe-points-and-interrupts.md); she retreats, fetches her corpse, and goes on. What must
  survive a restart [is on disk](docs/explanation/scopes-and-state.md).
- **The facts alone have no dependencies.** The `D2Dotnet` package reads files, tables, maps and memory. All but
  attaching to the running game and picturing its window works on any system.

## The main types

| Type | What it is |
| --- | --- |
| **`D2Dotnet`** | |
| `GameInstall` | The entry point: the game's files, tables and maps, from a Battle.net install or an extracted folder. |
| `GameDatabase` | The excel tables as typed records, and the game's texts. |
| `MapGenerator` | The maps of an act from a seed, as the game generates them. |
| `GameReader` | Reads a `GameSnapshot` of the running game: player, monsters, items, objects, quests. |
| **`D2Dotnet.Automation`** | |
| `GameAgent` | Everything the library can do, as methods grouped by noun: `agent.Travel`, `agent.Combat`, `agent.Town`. |
| `IGoal`, `Goals` | What a bot is after: the game, a difficulty, an act, a level, a runeword. |
| `GoalRunner`, `QuestRunner` | Run a goal's activities until none is left, and recover from what interrupts them. |
| `IActivity`, `QuestActivity` | One thing to do: a quest, levelling, a farming run. |
| `CharacterProfile` | A class's build as data: skills, stats, gear, mercenary, belt. |
| `IAttackStrategy`, `IBossTactic`, `ISurvivalPolicy` | Three of the roles you can replace: how she attacks, beats a boss, stays alive. |
| **`D2Dotnet.Automation.Windows`** | |
| `GameAttachment` | The running game, or one it starts, with the input hook installed. |
| **`D2Dotnet.Extensions.DependencyInjection`** | |
| `AddD2Automation` | Registers every role's default, keeping what you registered before it. |

## More to try

Direct her yourself, with [`GameAgent`](docs/how-to/game-agent.md):

```csharp
/// <summary>Three runs at Andariel, a new game each, sold up between them.</summary>
public static async Task AndarielRunsAsync(GameAgent agent, CancellationToken cancellationToken)
{
    for (var run = 0; run < 3; run++)
    {
        await agent.Town.VisitAsync(TownVisitProfile.Full, cancellationToken);
        await agent.Travel.ToAsync(AreaId.CatacombsLevel4, cancellationToken);
        await agent.Combat.KillAsync(MonsterId.Andariel, cancellationToken);
        await agent.Items.PickUpNearbyAsync(cancellationToken: cancellationToken);
        if (!await agent.Town.PortalHomeAsync(cancellationToken))
            await agent.Travel.ToAsync(agent.State.Town, cancellationToken);
        await agent.Session.NewGameAsync(agent.State.Difficulty, cancellationToken);
    }
}
```

Or only read: the maps of a seed, and what is around the player now. No hook, no input:

```csharp
using var game = GameInstall.Open(@"C:\Program Files (x86)\Diablo II Resurrected");
GeneratedAct act = game.Maps.Generate(seed: 0x3607656c, Difficulty.Hell, ActId.Act2);
Console.WriteLine($"Tal Rasha's true tomb is {act.StaffTomb}.");

using var process = GameProcess.Attach();
var reader = new GameReader(process, game.Data);
GameSnapshot snapshot = reader.ReadSnapshot();
foreach (var monster in snapshot.Enemies.Where(m => m.IsImmune(Element.Fire)))
    Console.WriteLine($"{monster.Id} at {monster.Position} is immune to fire.");
```

## The SampleBot

`src/SampleBot` is the repository's own bot: every quest of the five acts, side quests included, each difficulty in turn. It
farms gold when it is broke and the Countess for a runeword's runes. A panel over the game says what she does and why.

```bash
dotnet run --project src/SampleBot                  # plays; End stops it
dotnet run --project src/SampleBot -- --plan        # only lists the quests and their state
dotnet run --project src/SampleBot -- --trail       # plays, with a screenshot every three seconds
dotnet run --project src/D2Dotnet.Tools -- help     # the diagnostic commands: data, maps, probes
```

A game installed elsewhere than `C:\Program Files (x86)\Diablo II Resurrected` is named as the last argument.

## Documentation

The site is **[ffmathy.github.io/d2dotnet](https://ffmathy.github.io/d2dotnet/)**: the guides, the explanations and the API
reference, built from [`docs`](docs/index.md). In the repository:

- [The layers](docs/explanation/layers.md), [safe points and interrupts](docs/explanation/safe-points-and-interrupts.md)
  and [scopes and state](docs/explanation/scopes-and-state.md): how the automation works.
- [Maps](docs/maps.md), [memory](docs/memory.md) (Reign of the Warlock included) and
  [files](src/D2Dotnet/Files/README.md): the core library's parts and their limits.
- [The library's design](docs/design.md), and [the architecture](docs/architecture.md) with the plan it was built by.

## Building

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download) (pinned in [`global.json`](global.json)). The packages are
not on nuget.org yet: reference the projects, or pack them.

```bash
dotnet build D2Dotnet.slnx
dotnet test D2Dotnet.slnx
dotnet pack src/D2Dotnet -c Release
```

The solution needs Windows, as the input, the overlay and the SampleBot do; `D2Dotnet`, `D2Dotnet.Automation` and their
tests build anywhere. The whole test suite takes over twenty minutes, most of it the map generator's oracles;
`--filter "FullyQualifiedName!~D2Dotnet.Tests.Maps"` leaves those out.

## No game data in the repository

Nothing derived from Blizzard's files is committed: no excel files, texts, map tiles, or generated tables of names and stats.
The id enums are, because they are identifiers. Everything else is read from your own install at run time.

The tests build synthetic data. For the oracle tests, the build of `tests/D2Dotnet.Tests` downloads two pinned sources into the
gitignored `.cache/` folder ([`tests/Fixtures.targets`](tests/Fixtures.targets)):
[libd2](https://github.com/jaenster/libd2) at `00004e6` and [d2go](https://github.com/Farmith/d2go) at `1072577`. Without them
the tests that need them fail, never skip.

## Credits and licenses

D2Dotnet is MIT licensed, see [LICENSE](LICENSE). It contains code ported from other MIT projects, which keeps its
original copyright; [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) has their licenses, and the package carries them:

- [libd2](https://github.com/jaenster/libd2) by jaenster: the map generator (`Maps/`) and the excel reader's rules;
- d2go by Héctor Giménez (its repository is gone; here from [a fork](https://github.com/Farmith/d2go)): the memory layout and model (`Game/`,
  `Memory/`) and the id enums;
- [CascLib](https://github.com/ladislav-zezula/CascLib) by Ladislav Zezula: the CASC reader (`Files/Casc/`).

Diablo II and Diablo II: Resurrected are trademarks of Blizzard Entertainment, Inc. This project is not affiliated
with Blizzard and contains no game files.
