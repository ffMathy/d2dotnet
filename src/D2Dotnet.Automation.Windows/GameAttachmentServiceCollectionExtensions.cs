using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.World;
using D2Dotnet.Screen;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace D2Dotnet.Automation.Windows;

/// <summary>Registers an attached game (stage 69 of the architecture's migration, step 22; was the SampleBot's GoalHost.Run.cs's).</summary>
public static class GameAttachmentServiceCollectionExtensions
{
    /// <summary>
    /// Adds the attached game: its process and reader, its window, the input to it (<see cref="IGameInput"/>: window messages
    /// with the aim told through the hook, or every send refused without one; written down when a recording is made), its
    /// window before the character is in a game (<see cref="IGameEntryWindows"/>), and how units are clicked
    /// (<see cref="WindowsGameInputServiceCollectionExtensions.AddWindowsGameInput"/>). The window and the input are made on
    /// their first use, once the character is in a game. The attachment stays the caller's to dispose, after the provider.
    /// </summary>
    /// <param name="services">The services, with the automation's (<c>AddD2Automation</c>).</param>
    /// <param name="attached">The attached game.</param>
    public static IServiceCollection AddAttachedGame(this IServiceCollection services, GameAttachment attached)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(attached);
        return services
            .AddSingleton(attached.Process)
            .AddSingleton(attached.Reader)
            .AddSingleton(sp => WindowOf(sp, attached))
            .AddSingleton(sp => attached.Recorder is null
                ? InputTo(sp, attached, sp.GetRequiredService<GameWindow>())
                : new RecordedGameInput(InputTo(sp, attached, sp.GetRequiredService<GameWindow>()), attached.Recorder))
            .AddSingleton<IGameEntryWindows>(sp => new EntryWindows(sp, attached))
            // How units are clicked (stage 18): through memory with the hook in, else (no hook) searched for on the screen; the
            // clicks on units, the aim, the pictures, the stop key.
            .AddWindowsGameInput(attached.Hook, attached.Hook?.Memory);
    }

    // The game's window, as it is now.
    private static GameWindow WindowOf(IServiceProvider sp, GameAttachment attached) =>
        GameWindow.Of(attached.Process.ProcessId, sp.GetRequiredService<IGameClock>(), sp.GetRequiredService<ILogger<GameWindow>>());

    // The input to the game: window messages, the aim told through the hook. Under --plan or beside a running bot (no
    // hook: it only reads) none, every send refused.
    // Whatever an earlier run left held down in the game is let go of first (see WindowMessageInput.LetGoOfHeld).
    // Each send moves the game state's generation on (InstrumentedGameInput, stage 16).
    private static IGameInput InputTo(IServiceProvider sp, GameAttachment attached, GameWindow to)
    {
        var generation = sp.GetRequiredService<GameStateGeneration>();
        if (attached.Hook is not { } hook)
            return new InstrumentedGameInput(new NoInput(), generation);
        var input = new WindowMessageInput(to, hook, sp.GetRequiredService<IGameClock>(), sp.GetRequiredService<IActivityReporter>(), sp.GetRequiredService<InputStats>(),
            sp.GetRequiredService<ILogger<WindowMessageInput>>());
        input.LetGoOfHeld();
        return new InstrumentedGameInput(input, generation);
    }

    // (The title screen and the character selection have a window and an input of their own each; the provider's are made once
    // the character is in a game.)
    private sealed class EntryWindows(IServiceProvider services, GameAttachment attached) : IGameEntryWindows
    {
        public bool IsReadOnly => attached.IsReadOnly;

        public GameEntryWindow Open()
        {
            var window = WindowOf(services, attached);
            return new GameEntryWindow(window, InputTo(services, attached, window), () => GameScreen.Capture(window.Handle));
        }

        public Screenshot Capture() => GameScreen.Capture(attached.Process.ProcessId);
    }
}
