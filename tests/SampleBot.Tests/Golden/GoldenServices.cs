using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.World;
using D2Dotnet.Extensions.DependencyInjection;
using D2Dotnet.Files;
using D2Dotnet.Memory;
using Microsoft.Extensions.DependencyInjection;

namespace D2Dotnet.Automation.Tests.Golden;

/// <summary>
/// The game's provider of a golden test's bot (stage 69 of docs/architecture.md: Bot takes the provider and forwards to
/// the roles resolved from it): <c>AddD2Automation</c> over the replayed reader, the recording input, the hidden window
/// and the installed game's data and maps, the log and its reporter and events the bot's own (BotDiagnostics), as the
/// GoalHost registers them. Since stage 69's step 2 also the bot's clock and the learned click points (as the GoalHost
/// registers them) and the Windows input's roles without a hook (<c>AddWindowsGameInput</c>: the screen search, the clicks
/// on units and the aim), with her position read through the bot. Since step 3 the heartbeat, the trail and the
/// screenshots are the provider's (AddD2Automation and AddWindowsGameInput), over an event bus of the provider's own.
/// </summary>
internal static class GoldenServices
{
    /// <summary>
    /// A provider over <paramref name="reader"/>, <paramref name="input"/>, <paramref name="window"/> and
    /// <paramref name="game"/>, where she stands read by <paramref name="position"/>.
    /// </summary>
    public static ServiceProvider For(GameReader reader, IGameInput input, GameWindow window, GameInstall game, Func<Point> position) =>
        new ServiceCollection()
            .AddSingleton(game.Data)
            .AddSingleton(game.Maps)
            .AddSingleton(reader)
            .AddSingleton(input)
            .AddSingleton(window)
            .AddSingleton(BotDiagnostics.Reporter)
            .AddSingleton<IActivityReporter>(BotDiagnostics.Reporter)
            // (Stage 69, step 3: a bus of the provider's own, as each bot's heartbeat had: the guards, the trail and the stuck
            // watchdog's stop are the provider's now, and the golden bots of parallel tests must not see each other's
            // events. The log's lines still go to the bot's static bus, through BotDiagnostics.Log.)
            .AddSingleton<AutomationEventBus>()
            .AddSingleton<IAutomationEvents>(sp => sp.GetRequiredService<AutomationEventBus>())
            .AddSingleton(BotDiagnostics.Log)
            .AddSingleton(BotClock.Generation)
            .AddSingleton(BotClock.Clock)
            .AddSingleton<IGameClock>(BotClock.Clock)
            .AddSingleton(BotStores.Clicks)
            .AddD2Automation()
            .AddWindowsGameInput(hook: null, memory: null, _ => position)
            .BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
}
