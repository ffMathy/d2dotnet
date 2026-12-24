using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Persistence;
using D2Dotnet.Automation.Session;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.World;
using D2Dotnet.Files;
using D2Dotnet.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace D2Dotnet.Extensions.DependencyInjection;

/// <summary>
/// Registers what a run of a bot has round the automation's roles (stage 69 of the architecture's migration, step 22; was the
/// SampleBot's): the install, the bot's log, the way into a game, and the watchers of the bot in play.
/// </summary>
public static class GameServiceCollectionExtensions
{
    /// <summary>
    /// Adds the install's facts: the <see cref="GameInstall"/> (the caller's to dispose), its data, its maps, and the
    /// stash's stacking slots, read once here.
    /// </summary>
    /// <param name="services">The services.</param>
    /// <param name="install">The game's install.</param>
    public static IServiceCollection AddD2Dotnet(this IServiceCollection services, GameInstall install)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(install);
        return services
            .AddSingleton(install)
            .AddSingleton(install.Data)
            .AddSingleton(install.Maps)
            // The stash's stacking slots, read once from the install (stage 21: was StashPanel.LoadSlots into a static).
            .AddSingleton(StashLayout.From(install.Files));
    }

    /// <summary>Adds <paramref name="log"/> as the bot's log, with its reporter and its events, made before the provider.</summary>
    /// <param name="services">The services.</param>
    /// <param name="log">The run's log.</param>
    public static IServiceCollection AddRunLog(this IServiceCollection services, RunLog log)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(log);
        return services.AddSingleton(log.Reporter).AddSingleton(log.Events).AddSingleton(log.Activity);
    }

    /// <summary>
    /// Adds the <see cref="GameEntrance"/>: the way from the title screen or the character selection into an offline game. It
    /// needs the attached game's <see cref="IGameEntryWindows"/> and <see cref="GameReader"/>.
    /// </summary>
    /// <param name="services">The services.</param>
    public static IServiceCollection AddGameEntrance(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton(sp => new GameEntrance(sp.GetRequiredService<GameReader>(), sp.GetRequiredService<IGameEntryWindows>(),
            sp.GetRequiredService<IGameClock>(), sp.GetRequiredService<IChosenDifficultyStore>(), sp.GetRequiredService<ActivityLog>(),
            sp.GetRequiredService<DataFolder>(), Console.Out, sp.GetRequiredService<ILogger<GameEntry>>()) { Character = sp.GetService<CharacterChoice>(), CharacterDifficulties = sp.GetService<ICharacterDifficultyStore>() });
        return services;
    }

    /// <summary>
    /// Adds the watchers of the bot in play, in the order they start: the <see cref="Watchdog"/>, the <see cref="HangProbe"/>
    /// and the <see cref="IdleMonitor"/>. <see cref="GameWatchers.Start"/> starts them; the provider's end stops them.
    /// </summary>
    /// <param name="services">The services.</param>
    public static IServiceCollection AddGameWatchers(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton<GameWatchers>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<GameWatcher, Watchdog>(sp => new Watchdog(sp.GetRequiredService<GameReader>(), sp.GetRequiredService<IActivityReporter>(),
            sp.GetRequiredService<ActivityLog>(), sp.GetRequiredService<IGameClock>(), sp.GetRequiredService<Heartbeat>(), sp.GetRequiredService<ProofTrail>())
            { Events = sp.GetService<IAutomationEvents>(), Input = sp.GetService<IGameInput>() as InstrumentedGameInput }));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<GameWatcher, HangProbe>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<GameWatcher, IdleMonitor>());
        return services;
    }

    /// <summary>
    /// Adds the screenshot trail as a watcher, started with the others when <see cref="ProofTrailOptions.Enabled"/> is set:
    /// a picture every few seconds and at each key moment, trails kept two days, the screenshots within 1 GB.
    /// </summary>
    /// <param name="services">The services.</param>
    /// <param name="configure">Sets the options.</param>
    public static IServiceCollection AddProofTrail(this IServiceCollection services, Action<ProofTrailOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);
        var options = new ProofTrailOptions();
        configure(options);
        services.TryAddSingleton<GameWatchers>();
        services.TryAddSingleton(options);
        services.TryAddEnumerable(ServiceDescriptor.Singleton<GameWatcher, ProofTrailWatcher>());
        return services;
    }
}
