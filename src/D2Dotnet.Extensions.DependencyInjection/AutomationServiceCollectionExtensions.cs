using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.Persistence;
using D2Dotnet.Automation.Session;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace D2Dotnet.Extensions.DependencyInjection;

/// <summary>
/// Registers D2Dotnet.Automation (docs/architecture.md, section 3.1). Everything is added with <c>TryAdd</c>, so what a
/// bot registered first (its own store, its own reporter) is kept. So far: the process singletons of stage 14 (the
/// time, the reporter, the input counts, the event bus), the game clock of stage 15 (and its options of stage 23), the game state's generation of
/// stage 16 and the persistent stores of
/// stage 13; the layers join as they move into the library.
/// </summary>
public static class AutomationServiceCollectionExtensions
{
    /// <summary>Adds the automation's services not registered yet.</summary>
    public static IServiceCollection AddD2Automation(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        // Diagnostics: one each for the process.
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<ActivityReporter>();
        services.TryAddSingleton<IActivityReporter>(sp => sp.GetRequiredService<ActivityReporter>());
        services.TryAddSingleton<InputStats>();
        services.TryAddSingleton<AutomationEventBus>();
        services.TryAddSingleton<IAutomationEvents>(sp => sp.GetRequiredService<AutomationEventBus>());

        // The game state's generation (stage 16): moved on by every input sent and every clock wait.
        services.TryAddSingleton<GameStateGeneration>();

        // The one wait (stage 15): on the registered TimeProvider, logging through ILogger<GameClock> when one is
        // registered, each wait moving the generation on; a safe point of the heartbeat when the options say so (stage 23,
        // off by default).
        services.TryAddSingleton(new ClockOptions());
        services.TryAddSingleton(sp => new GameClock(sp.GetRequiredService<TimeProvider>(), sp.GetService<ILogger<GameClock>>(),
            sp.GetRequiredService<GameStateGeneration>(), sp.GetRequiredService<ClockOptions>()));
        services.TryAddSingleton<IGameClock>(sp => sp.GetRequiredService<GameClock>());

        // Persistence: the files of what the bot learns, in %LOCALAPPDATA%\D2Dotnet (or D2DOTNET_DATA).
        services.TryAddSingleton(_ => new DataFolder(DataFolder.DefaultPath()));
        services.TryAddSingleton<IWaypointStore, WaypointFileStore>();
        services.TryAddSingleton<ILearnedClickStore>(sp => new LearnedClickFileStore(sp.GetRequiredService<DataFolder>()));
        services.TryAddSingleton<ISocketCountStore, SocketCountFileStore>();
        services.TryAddSingleton<ICorpseStore, CorpseFileStore>();
        services.TryAddSingleton<IChosenDifficultyStore, ChosenDifficultyFileStore>();
        services.TryAddSingleton<IUiCalibrationStore, UiCalibrationFileStore>();
        services.TryAddSingleton<IQuestProgressStore, QuestProgressFileStore>();
        services.TryAddSingleton<IAreaDifficultyStore, AreaDifficultyFileStore>();
        services.TryAddSingleton<IGameOffsetsStore, GameOffsetsFileStore>();

        // Survival (stage 24): today's thresholds, and the decision tree that reads them (the monster table from the
        // registered game data tells which bosses poison). In shadow in the SampleBot until stage 25.
        services.TryAddSingleton(new SurvivalOptions());
        services.TryAddSingleton<ISurvivalPolicy>(sp => new DefaultSurvivalPolicy(sp.GetRequiredService<SurvivalOptions>(),
            sp.GetRequiredService<GameDatabase>()));

        // Session and death (stage 26): the retreat's rules (today's hit-and-run levels and avoidance window), and the one
        // new game a process may start for want of a route (once per process, as Bot._newGameForRoute was).
        services.TryAddSingleton(new RetreatOptions());
        services.TryAddSingleton<NewGameFallbackBudget>();

        // Town portals (stage 27): the arrival's rules (today's ambush rule on the way back, and the step clear of the
        // portal).
        services.TryAddSingleton(new ArrivalOptions());

        // Movement (stage 28): how far one Teleport reaches, and how long a cast's animation lasts (550 ms, the
        // Sorceress's at 0% faster cast rate, until the profile's breakpoints).
        services.TryAddSingleton(new TeleportOptions());
        services.TryAddSingleton(new CastTiming());
        return services;
    }
}
