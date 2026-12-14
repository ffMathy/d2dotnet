using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Interaction;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using Microsoft.Extensions.DependencyInjection;

namespace D2Dotnet.Docs.Samples.HowTo;

#region Task
/// <summary>Cain asked for the gossip of the act, once a visit, when she is rich enough to dawdle.</summary>
public sealed class ChatWithCain(INpcTalk npcs, HeartbeatPlayer player) : ITownTask
{
    public const string TaskName = "ChatWithCain";

    public string Name => TaskName;

    public bool ShouldRun(TownContext context, out string reason)
    {
        var rich = player.Player().TotalGold > 100_000;
        reason = rich ? "time for a chat with Cain" : "no time for a chat: gold first";
        return rich;
    }

    public async Task<TownTaskResult> RunAsync(TownContext context, CancellationToken cancellationToken = default)
    {
        await npcs.TalkToAsync(MonsterId.DeckardCain5, cancellationToken: cancellationToken);
        return TownTaskResult.Done;
    }
}
#endregion

#region Visits
/// <summary>The town visits with a task of one's own: the library's tasks and this one, run by one routine.</summary>
public sealed class MyTownVisits(TownTasks tasks, ChatWithCain chat, TownVisitEnds ends, Func<GameUi> newUi, IActivityReporter reporter, TownVisitState state)
    : ITownVisits
{
    /// <summary>The library's full visit, the chat last.</summary>
    private static readonly TownVisitProfile Full = new("full", [.. TownVisitProfile.Full.Steps, new TownStep(ChatWithCain.TaskName, "a chat with Cain")]);

    public async Task VisitAsync(TownVisitProfile profile, CancellationToken cancellationToken = default)
    {
        var ui = newUi();
        using (tasks.Begin(ui))     // the library's tasks click through the panels of the visit under way
        {
            var routine = new TownRoutine([.. tasks.All, chat], new Town(ends, ui), reporter, state);
            await routine.RunAsync(profile == TownVisitProfile.Full ? Full : profile, cancellationToken);
        }
    }

    private sealed class Town(TownVisitEnds ends, GameUi ui) : IVisitedTown
    {
        public bool InTown => ends.InTown;
        public bool CorpseInTown => ends.CorpseInTown;
        public Task EndVisitAsync(CancellationToken cancellationToken = default) => ends.EndVisitAsync(ui, cancellationToken);
    }
}
#endregion

internal static class TownTaskSamples
{
    #region Register
    public static IServiceCollection AddMyTownVisits(this IServiceCollection services) => services
        .AddSingleton<ChatWithCain>()
        .AddSingleton<ITownVisits, MyTownVisits>();     // before AddD2Automation, which keeps what is there
    #endregion
}
