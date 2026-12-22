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
/// <summary>Cain asked for the gossip of the act, once a visit, when the character is rich enough to dawdle.</summary>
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
/// <summary>The visits' routine with a task of one's own: the library's tasks and the chat, over the library's town.</summary>
public static class MyTownVisits
{
    /// <summary>The library's full visit, the chat last: sent by one's own activities as <c>new VisitTown(MyTownVisits.Full)</c>.</summary>
    public static readonly TownVisitProfile Full = new("full", [.. TownVisitProfile.Full.Steps, new TownStep(ChatWithCain.TaskName, "a chat with Cain")]);

    /// <summary>The routine <see cref="VisitTown"/>'s handler runs: every task of the library's, and the chat.</summary>
    public static TownRoutine Routine(TownTasks tasks, ChatWithCain chat, IActivityReporter reporter, TownVisitState state) =>
        new([.. tasks.All, chat], tasks.Town, reporter, state);
}
#endregion

internal static class TownTaskSamples
{
    #region Register
    public static IServiceCollection AddMyTownVisits(this IServiceCollection services) => services
        .AddSingleton<ChatWithCain>()
        // Before AddD2Automation, which keeps what is there: VisitTown's handler runs this routine.
        .AddSingleton(sp => MyTownVisits.Routine(sp.GetRequiredService<TownTasks>(), sp.GetRequiredService<ChatWithCain>(),
            sp.GetRequiredService<IActivityReporter>(), sp.GetRequiredService<TownVisitState>()));
    #endregion
}
