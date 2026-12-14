using D2Dotnet.Automation;
using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Goals;
using D2Dotnet.Automation.Quests;
using D2Dotnet.Game;
using Microsoft.Extensions.DependencyInjection;

namespace D2Dotnet.Docs.Samples.HowTo;

#region Quest
/// <summary>Radament killed in the sewers, then Atma told.</summary>
public sealed class RadamentsLairMyWay(QuestServices services) : QuestActivity(services)
{
    public override QuestId Quest => QuestId.Act2RadamentsLair;

    public override IReadOnlyList<MonsterId> RewardGivers => [MonsterId.Atma];

    public override int MinimumLevel(ActivityContext context) => 14;

    protected override Task RunQuestAsync(QuestContext q, CancellationToken cancellationToken) =>
        q.Steps
            .Travel(AreaId.SewersLevel3Act2)
            .KillBoss(MonsterId.Radament, required: true)
            .PickUp()
            .Proof("Radament dead")
            .DeliverTo(MonsterId.Atma, done: () => IsDone(q.Context))
            .RunAsync(cancellationToken);
}
#endregion

#region Shape
/// <summary>The Horadric Cube fetched from its chest in the Halls of the Dead: a shape the library has.</summary>
public sealed class TheCubeMyWay(QuestServices services)
    : FetchQuest(services, QuestId.Act2TheHoradricStaff, AreaId.HallsOfTheDeadLevel3, ObjectId.HoradricCubeChest, ItemId.HoradricCube)
{
    public override bool IsDone(ActivityContext context) => Services.HasItem(ItemId.HoradricCube);
}
#endregion

internal static class QuestSamples
{
    #region Register
    // Before everything else of the goal; PlacedActivity.AfterActivity puts it behind an activity instead.
    public static IServiceCollection AddMyQuest(this IServiceCollection services) => services
        .AddSingleton(sp => PlacedActivity.First(new RadamentsLairMyWay(sp.GetRequiredService<QuestServices>())));
    #endregion

    #region Run
    // From a script: run once, with the goal runner's recovery (a trip to town, a death) round it.
    public static Task<bool> RunAsync(GameAgent agent, QuestServices services, CancellationToken cancellationToken) =>
        agent.RunAsync(new RadamentsLairMyWay(services), cancellationToken);
    #endregion
}
