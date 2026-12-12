using D2Dotnet.Automation.Persistence;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.World;
using D2Dotnet.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace D2Dotnet.Automation.Windows;

/// <summary>
/// Registers the Windows side of the game's input (stage 69 of docs/architecture.md, step 2; was AddUnitTargeting of
/// stage 18, principle 5): how units are clicked, with the hook in the game <see cref="MemoryUnitTargeter"/> (and
/// nothing that searches the screen), without one <see cref="ScreenSearchTargeter"/>; the clicks on units
/// (<see cref="UnitClicks"/>) and the aim at the window (<see cref="GameWindowAim"/>).
/// </summary>
public static class WindowsGameInputServiceCollectionExtensions
{
    /// <summary>
    /// Adds <see cref="IUnitTargeter"/> for <paramref name="hook"/>: <see cref="MemoryUnitTargeter"/> when it is
    /// installed (with the hook as <see cref="IInputHook"/> and <paramref name="memory"/> as
    /// <see cref="IProcessMemoryWriter"/>), else <see cref="ScreenSearchTargeter"/>, which is then the only one registered;
    /// and <see cref="UnitClicks"/> (<see cref="IUnitClicks"/>) and <see cref="GameWindowAim"/> (<see cref="IScreenAim"/>)
    /// over it. Each needs the <see cref="IGameInput"/>, the <see cref="GameReader"/> and the <see cref="GameWindow"/>; the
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
    /// Where she stands, read afresh at each call. By default the game state's player after a heartbeat (as
    /// <c>Bot.Player()</c> reads her): <see cref="IGameState"/> invalidated, <see cref="IHeartbeat.Beat"/>, the player.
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
                position(sp), sp.GetRequiredService<IGameClock>()));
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
        return services;
    }

    private static Func<Point> HeartbeatPosition(IServiceProvider services) => () =>
    {
        var state = services.GetRequiredService<IGameState>();
        state.Invalidate();
        services.GetRequiredService<IHeartbeat>().Beat();
        return state.Player.Position;
    };
}
