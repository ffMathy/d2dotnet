using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Persistence;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace D2Dotnet.Automation.Windows;

/// <summary>
/// Registers the Windows side of the game's input (stage 69 of the architecture's migration, step 2; was AddUnitTargeting of
/// stage 18, principle 5): how units are clicked, with the hook in the game <see cref="MemoryUnitTargeter"/> (and
/// nothing that searches the screen), without one <see cref="ScreenSearchTargeter"/>; the clicks on units
/// (<see cref="UnitClicks"/>) and the aim at the window (<see cref="GameWindowAim"/>). Since step 3 also the stop key
/// (<see cref="EndKey"/>), the game window's pictures (<see cref="GameScreenshots"/>) and the diagnostics of a stalled
/// walk (<see cref="StallDiagnostics"/>); since step 5 the skill selections (<see cref="SkillSelection"/>).
/// </summary>
public static class WindowsGameInputServiceCollectionExtensions
{
    /// <summary>
    /// Adds <see cref="IUnitTargeter"/> for <paramref name="hook"/>: <see cref="MemoryUnitTargeter"/> when it is
    /// installed (with the hook as <see cref="IInputHook"/> and <paramref name="memory"/> as
    /// <see cref="IProcessMemoryWriter"/>), else <see cref="ScreenSearchTargeter"/>, which is then the only one registered;
    /// and <see cref="UnitClicks"/> (<see cref="IUnitClicks"/>) and <see cref="GameWindowAim"/> (<see cref="IScreenAim"/>,
    /// <see cref="IAimCalibration"/>)
    /// over it; <see cref="EndKey"/> (<see cref="IStopKey"/>, unless one is registered), <see cref="GameScreenshots"/>
    /// (<see cref="IScreenshots"/>, in the <see cref="DataFolder"/>'s screenshots folder, the registered
    /// <see cref="IScreenshotLayer"/> laid over each) and <see cref="StallDiagnostics"/> (over the hook, the
    /// <see cref="KeyBindingsCache"/> and the aim). Each needs the <see cref="IGameInput"/>, the <see cref="GameReader"/> and the <see cref="GameWindow"/>; the
    /// memory targeter the <see cref="IGameClock"/>, the screen search the <see cref="ILearnedClickStore"/> (and an
    /// <see cref="ILogger{TCategoryName}"/> when registered).
    /// </summary>
    /// <param name="services">The services.</param>
    /// <param name="hook">The hook in the game, or null when none is installed.</param>
    /// <param name="memory">
    /// Writes into the game, through the hook's handle (<see cref="InputHook.Memory"/>); required with a hook, ignored
    /// without one.
    /// </param>
    /// <param name="playerPosition">
    /// Where the character stands, read afresh at each call. By default the game state's player after a heartbeat (as
    /// <c>Bot.Player()</c> reads them): <see cref="IGameState"/> invalidated, a beat of the <see cref="Heartbeat"/>, the beat's player.
    /// </param>
    public static IServiceCollection AddWindowsGameInput(this IServiceCollection services, IInputHook? hook,
        IProcessMemoryWriter? memory, Func<IServiceProvider, Func<Point>>? playerPosition = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        var position = playerPosition ?? HeartbeatPosition;
        if (hook is not null)
        {
            if (memory is null)
                throw new ArgumentNullException(nameof(memory), "The hook's writer is needed to click through memory.");
            services.AddSingleton(hook);
            services.AddSingleton(memory);
            services.AddSingleton(sp => new MemoryUnitTargeter(sp.GetRequiredService<IGameInput>(), memory,
                MemoryUnitTargeter.HoverAddress(sp.GetRequiredService<GameReader>()), sp.GetRequiredService<GameWindow>(),
                position(sp), sp.GetRequiredService<IGameClock>())
            {
                // Mode 10: casting (the game's player modes); how long, by their faster cast rate.
                // (Their cast frames at the game's 25 a second: Players.CastingFrames.)
                CastUnderWay = () => sp.GetRequiredService<GameReader>().ReadMainPlayer() is { Mode: 10 } character
                    ? TimeSpan.FromSeconds(character.CastingFrames / 25.0) : null,
            });
            services.AddSingleton<IUnitTargeter>(sp => sp.GetRequiredService<MemoryUnitTargeter>());
        }
        else
        {
            services.AddSingleton(sp =>
            {
                var reader = sp.GetRequiredService<GameReader>();
                return new ScreenSearchTargeter(sp.GetRequiredService<IGameInput>(), reader.ReadHover,
                    sp.GetRequiredService<GameWindow>(), position(sp), sp.GetRequiredService<ILearnedClickStore>(),
                    sp.GetService<ILogger<ScreenSearchTargeter>>());
            });
            services.AddSingleton<IUnitTargeter>(sp => sp.GetRequiredService<ScreenSearchTargeter>());
        }

        // The clicks on units (was the SampleBot's ClickTargets): its own search on the screen made only when a click asks
        // for one beside the hook, never registered.
        services.AddSingleton(sp => new UnitClicks(sp.GetRequiredService<IUnitTargeter>(), sp.GetRequiredService<IGameInput>(),
            sp.GetRequiredService<GameReader>().ReadHover, sp.GetRequiredService<GameWindow>(), position(sp), sp.GetRequiredService<ILearnedClickStore>(),
            sp.GetService<ILogger<ScreenSearchTargeter>>()));
        services.AddSingleton<IUnitClicks>(sp => sp.GetRequiredService<UnitClicks>());

        // The aim at the window (was the SampleBot's Bot.Aim, AimHeightFor and Calibrate).
        services.AddSingleton(sp => new GameWindowAim(sp.GetRequiredService<IGameInput>(), sp.GetRequiredService<GameWindow>(),
            sp.GetRequiredService<GameReader>(), position(sp), sp.GetRequiredService<IUnitTargeter>(), sp.GetService<ILogger<GameWindowAim>>()));
        services.AddSingleton<IScreenAim>(sp => sp.GetRequiredService<GameWindowAim>());
        services.AddSingleton<IAimCalibration>(sp => sp.GetRequiredService<GameWindowAim>());

        // The stop key (stage 69, step 3: was the SampleBot's EndKey): End held down, the heartbeat's first guard reads it.
        services.TryAddSingleton<IStopKey>(sp => new EndKey(sp.GetRequiredService<GameWindow>()));

        // The game window's pictures (was the SampleBot's Bot.Screenshot and Save): in the data folder's screenshots folder,
        // the overlay's last frame laid over each when one is registered.
        services.AddSingleton(sp => GameScreenshots.Of(sp.GetRequiredService<GameWindow>(),
            GameScreenshots.FolderIn(sp.GetRequiredService<DataFolder>().Path), sp.GetService<IScreenshotLayer>(),
            sp.GetService<ILogger<GameScreenshots>>()));
        services.AddSingleton<IScreenshots>(sp => sp.GetRequiredService<GameScreenshots>());

        // What the game makes of the input while a walk stalls (was the SampleBot's StallInput and WatchInput).
        services.AddSingleton(sp => new StallDiagnostics(sp.GetRequiredService<GameReader>(), sp.GetRequiredService<IGameInput>(),
            sp.GetRequiredService<IScreenAim>(), sp.GetRequiredService<GameWindow>(), hook as InputHook,
            sp.GetRequiredService<KeyBindingsCache>()));
        // (Stage 69, step 8: the walk watches a stall through the Steps' IStallWatch, was ILegacyMovement.WatchInput.)
        services.AddSingleton<IStallWatch>(sp => sp.GetRequiredService<StallDiagnostics>());
        // The game's window as the client area the teleport path measures (stage 69, step 8: the TeleportPlanner's).
        services.TryAddSingleton<IClientArea>(sp => sp.GetRequiredService<GameWindow>());

        // The skill selections (stage 69, step 5: was the SampleBot's SkillBinder): Attack made the left skill, its icon found
        // in pictures of the window; their read as Bot.Player() reads them.
        services.AddSingleton(sp => new SkillSelection(sp.GetRequiredService<GameWindow>(), sp.GetRequiredService<IGameInput>(),
            sp.GetRequiredService<GameReader>(), HeartbeatPlayer(sp), sp.GetRequiredService<PanelCloser>(), sp.GetRequiredService<IGameClock>(),
            sp.GetService<ILogger<SkillSelection>>()));
        services.AddSingleton<ISkillSelection>(sp => sp.GetRequiredService<SkillSelection>());
        return services;
    }

    // Them, read as Bot.Player() reads them: the game state invalidated, a heartbeat, the beat's player.
    // (The player returned is the beat's, the one its guards checked, as Bot.Player() returns it: another thread's wait may
    // move the generation on between the beat and a read of the state's player.)
    /// <summary>
    /// The recording of the game window's last seconds (<see cref="GameRecording"/>), written out at each death and when asked;
    /// started with the game's watchers when <see cref="GameRecordingOptions.Enabled"/> is set. Needs the screenshots
    /// <see cref="AddWindowsGameInput"/> registers.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configure">Whether it runs, and how many seconds it keeps.</param>
    public static IServiceCollection AddGameRecording(this IServiceCollection services, Action<GameRecordingOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);
        var options = new GameRecordingOptions();
        configure(options);
        services.TryAddSingleton(options);
        services.TryAddSingleton(sp =>
        {
            var screenshots = sp.GetRequiredService<GameScreenshots>();
            return new GameRecording(() => screenshots.Capture(GameRecording.Halvings), screenshots.Folder, sp.GetRequiredService<DataFolder>().Path,
                sp.GetRequiredService<IAutomationEvents>(), sp.GetRequiredService<GameRecordingOptions>(), sp.GetRequiredService<IGameClock>(),
                sp.GetService<ILogger<GameRecording>>());
        });
        services.TryAddSingleton<IScreenRecording>(sp => sp.GetRequiredService<GameRecording>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<GameWatcher, GameRecording>(sp => sp.GetRequiredService<GameRecording>()));
        return services;
    }

    // (One read for both: the library's HeartbeatPlayer, which takes the player of a beat already under way.)
    private static Func<MainPlayer> HeartbeatPlayer(IServiceProvider services) =>
        new HeartbeatPlayer(services.GetRequiredService<IGameState>(), services.GetRequiredService<Heartbeat>()).Player;

    // Where the character stands, read the same way (stage 69, step 21: the beat's player, as the SampleBot gave it through Bot.Player()).
    private static Func<Point> HeartbeatPosition(IServiceProvider services)
    {
        var player = HeartbeatPlayer(services);
        return () => player().Position;
    }
}
