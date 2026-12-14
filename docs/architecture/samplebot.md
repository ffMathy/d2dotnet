# 9. The SampleBot after

The SampleBot holds its goal, its options and where its two farming activities come in, and nothing about how: 394 lines in
four files (`SampleBotServicesTests` and `GenericHostTests` keep it so).

| File | Holds |
|------|-------|
| `Program.cs` | The Generic Host: `BotOptions` from the configuration (the old flags, `D2_RUN`, `D2_HANG`), the `GoalHost` as its service, the timer and keep-awake (`ProcessTuning`), the exit code. |
| `BotOptions.cs` | The options and the flags' names. |
| `SampleBotServices.cs` | `AddSampleBot`: the SampleBot's choices, then the library's defaults. |
| `GoalHost.cs` | The run: the game attached, its provider built, she in a game, then what the options ask for (the quests, `--town`, `--new-game`, `--plan`, a command of the tool...). |

```csharp
// src/SampleBot/SampleBotServices.cs, shortened: WHAT.
public static IServiceCollection AddSampleBot(this IServiceCollection services) => services
    .AddSingleton(new ClockOptions { BeatOnWait = true })               // every wait a safe point
    .AddSingleton<ILearnedClickStore>(...)                              // Akara's measured Trade height before any is learned
    .AddSingleton(sp => PlacedActivity.First(new GoldFarmRun(...)))     // broke: gold before anything else
    .AddSingleton(sp => PlacedActivity.AfterActivity(new BossRun(..., BossRuns.CountessForRunewordRunes, ...),
        a => a is RespecActivity))                                      // Countess runs after Akara's respec
    .AddSingleton(sp => Goals.CompleteEachDifficulty(QuestScope.AllQuests, sp.GetRequiredService<QuestCatalog>(),
        sp.GetServices<PlacedActivity>()))                              // every quest, side quests included
    .AddD2Automation()                                                  // L1-L5, every default role (TryAdd)
    .AddCharacterProfiles();                                            // 8 classes; chosen from the game

// src/SampleBot/GoalHost.cs, shortened: the game's provider, made once the game is attached.
using var game = GameInstall.Open(options.InstallPath);
using var log = new RunLog(Console.Out);
using var attached = GameAttachment.Attach(new() { InstanceName = "SampleBot", ReadOnly = options.Plan, Record = options.Record }, ...);
using var provider = new ServiceCollection()
    .AddRunLog(log).AddD2Dotnet(game).AddSampleBot()
    .AddAttachedGame(attached)                                          // the window, the hook's input, memory targeting
    .AddGameEntrance().AddGameWatchers()
    .AddProofTrail(o => (o.Enabled, o.Seconds) = (options.Trail, options.TrailSeconds))
    .AddOverlay()
    .BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
if (await provider.GetRequiredService<GameEntrance>().EnterAsync(ct) is not { } context)
    return 1;
provider.GetRequiredService<CurrentGame>().OpenGameScope();             // her class read, her profile chosen
await provider.GetRequiredService<QuestRunner>().RunAsync(cancellationToken: ct);
```

Where it differs from the first sketch, and why: the game's provider is not the host's, since which input is registered
depends on whether the hook went in; the host gets no raw arguments (`BotOptions` turns the old flags into configuration,
as a flag after a flag would be taken for its value); and the goal is each difficulty in turn (`CompleteEachDifficulty`):
once nothing is left to do on one, `QuestRunner` goes on to the next and runs the goal again. Any other goal ends the run
when none of its candidates is due.

The library's goals (`Goals`): `CompleteGame(upTo, scope, catalog, extras)`, `CompleteDifficulty(scope, catalog, extras)`,
`CompleteEachDifficulty`, `CompleteAct`, `ReachLevel`, `ObtainRuneword` and `Only`. The first three offer the catalogue's activities in order (the respec,
the rewards and the waypoints among the quests) with the extras (`PlacedActivity`) in their places.

The town routine, levelling and binding skills are not candidates. The selector puts levelling first when the
level is below `IRequiredLevelPolicy`. `ActivityPreparation` does the rest before each activity (heal, spend
points, bind skills, rewards, books, the town visit), as the old `QuestRunner.Run` did.
