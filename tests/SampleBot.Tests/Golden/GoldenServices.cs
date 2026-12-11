using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Extensions.DependencyInjection;
using D2Dotnet.Files;
using D2Dotnet.Memory;
using Microsoft.Extensions.DependencyInjection;

namespace D2Dotnet.Automation.Tests.Golden;

/// <summary>
/// The game's provider of a golden test's bot (stage 69 of docs/architecture.md: Bot takes the provider and forwards to
/// the roles resolved from it): <c>AddD2Automation</c> over the replayed reader, the recording input, the hidden window
/// and the installed game's data and maps, the log and its reporter and events the bot's own (BotDiagnostics), as the
/// GoalHost registers them.
/// </summary>
internal static class GoldenServices
{
    /// <summary>A provider over <paramref name="reader"/>, <paramref name="input"/>, <paramref name="window"/> and <paramref name="game"/>.</summary>
    public static ServiceProvider For(GameReader reader, IGameInput input, GameWindow window, GameInstall game) =>
        new ServiceCollection()
            .AddSingleton(game.Data)
            .AddSingleton(game.Maps)
            .AddSingleton(reader)
            .AddSingleton(input)
            .AddSingleton(window)
            .AddSingleton(BotDiagnostics.Reporter)
            .AddSingleton<IActivityReporter>(BotDiagnostics.Reporter)
            .AddSingleton(BotDiagnostics.Events)
            .AddSingleton<IAutomationEvents>(BotDiagnostics.Events)
            .AddSingleton(BotDiagnostics.Log)
            .AddD2Automation()
            .BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
}
