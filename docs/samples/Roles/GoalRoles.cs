using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Farming;
using D2Dotnet.Automation.Goals;
using D2Dotnet.Automation.Quests;
using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using Microsoft.Extensions.DependencyInjection;

using Wolverine;

namespace D2Dotnet.Docs.Samples.Roles;

internal static class GoalRoles
{
    #region ILevellingPlan
    public static string BeforeAndariel(ILevellingPlan plan, int level) =>
        level >= plan.BossLevel(Difficulty.Normal, QuestId.Act1SistersToTheSlaughter)
            ? "ready for Andariel"
            : $"first to {string.Join(" or ", plan.Areas(Difficulty.Normal, ActId.Act1, level))}";
    #endregion

    #region ILevellingQuests
    public static async Task ToTristramAsync(ILevellingQuests quests, CancellationToken cancellationToken)
    {
        if (quests.QuestDone(QuestId.Act1TheSearchForCain))
            await quests.EnterTristramAsync(cancellationToken);
    }
    #endregion

    #region ILevellingProgress
    public static string What(ILevellingProgress levelling) => levelling.Levelling ? $"levelling in {levelling.LevellingIn}" : "questing";
    #endregion

    #region IQuestActivity
    public static IEnumerable<IQuestActivity> QuestsOf(QuestCatalog catalog, ActId act) =>
        catalog.ForAct(act, QuestScope.RequiredQuests).OfType<IQuestActivity>();
    #endregion

    #region IFundsRequests
    public static void SaveUp(IFundsRequests funds)
    {
        if (funds.Open is null)
            funds.Request(20_000, "the Leaf staff");
    }
    #endregion

    #region IFundsGoal
    public static string Saving(IFundsGoal funds, int gold) => funds.Goal is { } goal ? $"{gold:N0} of {goal.Target:N0} gold for {goal.ForWhat}" : "nothing to save up for";
    #endregion

    #region IPlaceDanger
    public static bool MayGo(IPlaceDanger danger, MainPlayer her) => danger.TooDangerous(her, AreaId.ChaosSanctuary, Difficulty.Nightmare) is null;
    #endregion

    #region IWaitReason
    public static string WhyNotYet(IRequiredLevelPolicy levels, IActivity activity) => (levels as IWaitReason)?.Why(activity) ?? "levelling first";
    #endregion

    #region IQuestPanels
    public static async Task ReadTheBookAsync(IQuestPanels panels, Item book, CancellationToken cancellationToken)
    {
        await panels.OpenInventoryAsync(cancellationToken);
        panels.RightClickInInventory(book);
        panels.ClosePanels();
    }
    #endregion

    #region IActivityPreparation
    // What comes before a try, run by hand: the visit to town, the points, the level it asks.
    public static Task GetReadyAsync(IActivityPreparation preparation, IActivity activity, CancellationToken cancellationToken) =>
        preparation.PrepareAsync(activity, choresDone: false, cancellationToken);
    #endregion

    #region IActivityPreparationSteps
    // The preparation and the try as one routine: the way to town, the visit and the try's own steps show in one tree.
    public static Routine GetReadyThenRun(IActivityPreparation preparation, IActivity activity, ActivityContext context) =>
        Preparations.Prepare(preparation, activity, choresDone: false).Then(ActivityRuns.Of(activity, context));
    #endregion
}

#region IActivity
// Clears the Cold Plains once; done for this run when it has run.
public sealed class ClearColdPlains(QuestServices services) : IActivity
{
    private bool _done;

    public string Title => "Clearing the Cold Plains";
    public string LogName => "ColdPlains";
    public IReadOnlyList<MonsterId> RewardGivers => [];

    public bool IsDone(ActivityContext context) => _done;
    public Readiness Readiness(ActivityContext context) => Automation.Activities.Readiness.Ready;
    public int MinimumLevel(ActivityContext context) => 3;

    public async Task RunAsync(ActivityContext context, CancellationToken cancellationToken = default)
    {
        await services.Bus.InvokeAsync(new TravelTo(AreaId.ColdPlains), cancellationToken);
        await services.Bus.InvokeAsync(new ExploreLevel(), cancellationToken);
        _done = true;
    }
}
#endregion

#region IActivitySteps
// The Cold Plains cleared as a routine: the journey and the exploring nest, so the panel shows each hop and room under it.
public sealed class ClearColdPlainsSteps(QuestServices services) : IActivitySteps
{
    private bool _done;

    public string Title => "Clearing the Cold Plains";
    public string LogName => "ColdPlains";
    public IReadOnlyList<MonsterId> RewardGivers => [];

    public bool IsDone(ActivityContext context) => _done;
    public Readiness Readiness(ActivityContext context) => Automation.Activities.Readiness.Ready;
    public int MinimumLevel(ActivityContext context) => 3;

    public Routine Run(ActivityContext context) =>
        services.Travel(AreaId.ColdPlains).Then(services.Explore()).Then(Routines.Do("", _ =>
        {
            _done = true;
            return Task.CompletedTask;
        }));

    public Task RunAsync(ActivityContext context, CancellationToken cancellationToken = default) =>
        services.Runner.RunAsync(Run(context), cancellationToken: cancellationToken);
}
#endregion

#region ILevellingAreaSelector
// Levels in the Pit and nowhere else.
public sealed class OnlyThePit : ILevellingAreaSelector
{
    public IReadOnlyList<AreaId> Choose(ActivityContext context, int characterLevel) => [AreaId.PitLevel1, AreaId.PitLevel2];
    public IReadOnlyList<AreaId> EasierThan(IReadOnlyList<AreaId> tooHard, int characterLevel) => [];

    public static void Register(IServiceCollection services) => services.AddSingleton<ILevellingAreaSelector, OnlyThePit>();
}
#endregion

#region IFundsActivity
// Put first by the selector while a request is open; the request answered when the gold is there.
public sealed class SellEverything(QuestServices services, IMessageBus bus, IFundsRequests funds) : IFundsActivity
{
    public string Title => "Gold for a purchase";
    public string LogName => "Gold";
    public IReadOnlyList<MonsterId> RewardGivers => [];

    public bool IsDone(ActivityContext context) => funds.Open is null;
    public Readiness Readiness(ActivityContext context) => Automation.Activities.Readiness.Ready;
    public int MinimumLevel(ActivityContext context) => 1;

    public async Task RunAsync(ActivityContext context, CancellationToken cancellationToken = default)
    {
        await bus.InvokeAsync(new VisitTown(TownVisitProfile.Selling), cancellationToken);
        if (services.Player().TotalGold >= funds.Target)
            funds.Satisfied();
    }
}
#endregion

#region IGoal
// Level 30: Normal's quests are the way there, and none is left to do once she is there.
public sealed class LevelThirty(QuestCatalog catalog, IGameState state) : IGoal
{
    public string Name => "level 30";
    public bool IsAchieved(ActivityContext context) => state.Player.Level >= 30;
    public IEnumerable<IActivity> Candidates(ActivityContext context) =>
        IsAchieved(context) ? [] : catalog.ForDifficulty(Difficulty.Normal, QuestScope.AllQuests);

    public static void Register(IServiceCollection services) => services.AddSingleton<IGoal, LevelThirty>();
}
#endregion

#region IActivitySelector
// The first candidate that is not done and ready, without the library's rules for gold.
public sealed class FirstReady : IActivitySelector
{
    public ActivityChoice? Next(IReadOnlyList<IActivity> candidates, ActivityContext context) =>
        candidates.FirstOrDefault(a => !a.IsDone(context) && a.Readiness(context).IsReady) is { } activity
            ? new ActivityChoice(activity, "the next one on the list")
            : null;

    public static void Register(IServiceCollection services) => services.AddSingleton<IActivitySelector, FirstReady>();
}
#endregion

#region IInterruptHandler
// Ends the run at the first death instead of trying again (one of the GoalRunner's list).
public sealed class OneLife : IInterruptHandler
{
    public bool CanHandle(AutomationInterruptedException interrupt) => interrupt is CharacterDiedException;

    public Task<InterruptResolution> HandleAsync(AutomationInterruptedException interrupt, InterruptContext context, CancellationToken cancellationToken = default) =>
        Task.FromResult(InterruptResolution.Stop);
}
#endregion

#region IRequiredLevelPolicy
// Never levels before a quest beyond what the quest itself asks.
public sealed class NoGrinding : IRequiredLevelPolicy
{
    public int RequiredLevel(IActivity activity, ActivityContext context) => activity.MinimumLevel(context);

    public void Record(IActivity activity, TryOutcome outcome)
    {
    }

    public static void Register(IServiceCollection services) => services.AddSingleton<IRequiredLevelPolicy, NoGrinding>();
}
#endregion

#region IWaveLevelling
// Levels on Baal's waves until she reaches level 90.
public static class LevelTo90
{
    public static Task RunAsync(IWaveLevelling waves, Func<int> level, CancellationToken cancellationToken) =>
        waves.LevelOnWavesAsync(() => level() >= 90, cancellationToken);
}
#endregion

#region IDeferrableActivity
// Puts off every farm run that may be put off, before the selector looks.
public static class PutOffTheRuns
{
    public static void Now(IEnumerable<IActivity> activities)
    {
        foreach (var run in activities.OfType<IDeferrableActivity>())
            run.PutOff("the quests come first today");
    }
}
#endregion

#region ILifeExit
// Out of the game for her life, unless it came back before the menu's Save and Exit.
public static class LeaveForLife
{
    public static async Task<bool> RunAsync(ILifeExit exit, CancellationToken cancellationToken) =>
        await exit.ExitForLifeAsync("Life is at 20%.", cancellationToken);
}
#endregion
