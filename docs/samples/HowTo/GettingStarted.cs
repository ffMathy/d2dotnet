#region Usings
using D2Dotnet.Automation;
using D2Dotnet.Automation.Goals;
using D2Dotnet.Automation.Persistence;
using D2Dotnet.Automation.Session;
using D2Dotnet.Automation.World;
using D2Dotnet.Automation.Windows;
using D2Dotnet.Extensions.DependencyInjection;
using D2Dotnet.Files;
using Microsoft.Extensions.DependencyInjection;
#endregion

namespace D2Dotnet.Docs.Samples.HowTo;

internal static class GettingStarted
{
    public static async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        #region Bot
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
        try
        {
            await bot.GetRequiredService<QuestRunner>().RunAsync(cancellationToken: cancellationToken);
        }
        catch (AutomationStoppedException stopped) // (End pressed, or the run gave up: it says why)
        {
            Console.WriteLine(stopped.Message);
            return 2;
        }
        #endregion
        return 0;
    }
}
