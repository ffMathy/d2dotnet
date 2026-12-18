using D2Dotnet.Automation.Navigation;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Interaction;
using D2Dotnet.Automation.Town;
using D2Dotnet.Game;
using Wolverine;

namespace D2Dotnet.Docs.Samples.Roles;

internal static class TownRoles
{
    #region IGoldRequests
    // A purchase she cannot pay: the gold farming is asked for it, and told when it was bought.
    public static void AskFor(IGoldRequests gold) => gold.Request(50_000, "a Monarch for Spirit");
    #endregion

    #region IMercenaryKindCheck
    public static void OnArrival(IMercenaryKindCheck mercenary) => mercenary.CheckMercenaryKind();
    #endregion

    #region INpcMenu
    // The second row of Cain's menu, until the panel the caller waits for is there.
    public static Task<bool> PickAsync(INpcMenu menu, Func<bool> open, CancellationToken cancellationToken) =>
        menu.ChooseOptionByKeysAsync(MonsterId.DeckardCain5, open, settle: 1, option: 1, cancellationToken);
    #endregion

    #region IRepairBudget
    public static bool WorthTheTrip(IRepairBudget budget, double lowestDurability) =>
        lowestDurability < 0.2 && budget.RepairsAffordable();
    #endregion

    #region IRestockPlan
    public static string ShoppingList(IRestockPlan plan)
    {
        var (belt, spare) = plan.PotionsWanted();
        return $"{belt} potions for the belt, {spare} to carry, {plan.Antidotes()} antidotes, at least {plan.MinKeys} keys";
    }
    #endregion

    #region IBeltUse
    // Told of the belt as it came back, when the plan learns from it: what it changed, or nothing.
    public static string? Learned(IRestockPlan plan, Belt belt) => (plan as IBeltUse)?.Observe(belt);
    #endregion

    #region HealInTown
    // An action is a command, sent through Wolverine's bus: her town's healer talked to below 80 %.
    public static Task HealAsync(IMessageBus bus, CancellationToken cancellationToken) =>
        bus.InvokeAsync(new HealInTown(Below: 80), cancellationToken);
    #endregion


    #region ITownPortalHere
    // The way out first, then the fight; from town the same portal takes her back.
    public static async Task WithAWayOutAsync(ITownPortalHere portal, Func<Task> fight, CancellationToken cancellationToken)
    {
        await portal.OpenPortalHereAsync(cancellationToken);
        await fight();
    }
    #endregion

    #region ITownPortalTrips
    // The role reads (the scrolls carried); the trip itself is the command TakePortalHome.
    public static async Task<bool> HomeByPortalAsync(ITownPortalTrips portals, IMessageBus bus, CancellationToken cancellationToken) =>
        portals.ScrollsCarried() > 0 && await bus.InvokeAsync<bool>(new TakePortalHome("no room for more loot"), cancellationToken);
    #endregion

    #region VisitTown
    public static Task SellAsync(IMessageBus bus, CancellationToken cancellationToken) =>
        bus.InvokeAsync(new VisitTown(TownVisitProfile.Selling), cancellationToken);
    #endregion

    #region IItemTransmuter
    // This very ring, of the ones she carries, with the rest of its craft.
    public static Task<Item> CraftAsync(IItemTransmuter cube, Item ring, IReadOnlyList<Item> others, CancellationToken cancellationToken) =>
        cube.TransmuteItemsAsync([ring, .. others], "a Caster Ring", item => item.Quality == ItemQuality.Crafted, cancellationToken);
    #endregion

    #region ITransmuter
    public static Task MakeTheStaffAsync(ITransmuter cube, CancellationToken cancellationToken) =>
        cube.TransmuteAsync([ItemId.StaffOfKings, ItemId.AmuletOfTheViper], ItemId.HoradricStaff, cancellationToken: cancellationToken);
    #endregion

    #region IVisitedTown
    public static async Task CloseAsync(IVisitedTown town, CancellationToken cancellationToken)
    {
        if (town.InTown)
            await town.EndVisitAsync(cancellationToken);
    }
    #endregion
}

#region ITownTask
// Greets Kashya. A visit's profile names the task ("SayHello") in a step.
public sealed class SayHello(INpcTalk npcs) : ITownTask
{
    public string Name => "SayHello";

    public bool ShouldRun(TownContext context, out string reason)
    {
        reason = "Kashya likes to be greeted";
        return context.Profile.Name == "full";
    }

    public async Task<TownTaskResult> RunAsync(TownContext context, CancellationToken cancellationToken = default) =>
        await npcs.TalkToAsync(MonsterId.Kashya, cancellationToken: cancellationToken) ? TownTaskResult.Done : TownTaskResult.Skipped;
}
#endregion

#region ITownTaskSteps
// Greets Kashya as a routine: the walk to her and the talk show under the visit's step.
public sealed class SayHelloSteps(INpcTalk npcs) : ITownTaskSteps
{
    public string Name => "SayHello";

    public bool ShouldRun(TownContext context, out string reason)
    {
        reason = "Kashya likes to be greeted";
        return context.Profile.Name == "full";
    }

    public Routine Run(TownContext context, StrongBox<TownTaskResult> result)
    {
        var talked = new StrongBox<bool>();
        return NpcTalks.To(npcs, MonsterId.Kashya, talked).Then(Routines.Do("", _ =>
        {
            result.Value = talked.Value ? TownTaskResult.Done : TownTaskResult.Skipped;
            return Task.CompletedTask;
        }));
    }

    public async Task<TownTaskResult> RunAsync(TownContext context, CancellationToken cancellationToken = default)
    {
        var result = new StrongBox<TownTaskResult>();
        await new RoutineRunner().RunAsync(Run(context, result), cancellationToken: cancellationToken);
        return result.Value;
    }
}
#endregion
