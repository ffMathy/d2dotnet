using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.Interaction;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using Microsoft.Extensions.DependencyInjection;

namespace D2Dotnet.Docs.Samples.Roles;

internal static class InteractionRoles
{
    #region ICinematics
    // Through Tyrael's gate: the act's closing cinematic skipped, and the arrival in the next act.
    public static async Task<bool> IntoAct5Async(ICinematics cinematics, CancellationToken cancellationToken)
    {
        if (!await cinematics.WaitThroughCinematicAsync(AreaId.Harrogath, cancellationToken: cancellationToken))
            return false;
        await cinematics.SkipArrivalAsync(cancellationToken);
        return true;
    }
    #endregion

    #region INearbyLoot
    public static Task AfterTheFightAsync(INearbyLoot loot, CancellationToken cancellationToken) =>
        loot.PickUpNearbyAsync(cancellationToken);
    #endregion

    #region INearbyObjects
    public static Task ShrinesOnTheWayAsync(INearbyObjects objects, CancellationToken cancellationToken) =>
        objects.UseNearbyObjectsAsync(shrinesOnly: true, cancellationToken);
    #endregion

    #region INpcTalk
    // Two seconds of speech are let run before the dialog is closed; some quests want the whole of it.
    public static Task<bool> TellAkaraAsync(INpcTalk npcs, CancellationToken cancellationToken) =>
        npcs.TalkToAsync(MonsterId.Akara, speech: 2, cancellationToken);
    #endregion

    #region INpcTalkSteps
    // A talk to Akara and a word after it, as one routine: "talking to Akara" and its steps show under whatever nests it.
    public static Routine AkaraThenSay(INpcTalk talk) =>
        NpcTalks.To(talk, MonsterId.Akara, new System.Runtime.CompilerServices.StrongBox<bool>())
            .Then(Routines.Do("Akara heard", _ => Task.CompletedTask));
    #endregion

    #region IObjectReach
    // Chests gone for from further off, as a gold run wants.
    public static void Greedy(IObjectReach reach) => reach.ObjectReach = 40;
    #endregion

    #region IObjectUse
    public static Task<bool> OpenTheCubeChestAsync(IObjectUse objects, IGameState state, CancellationToken cancellationToken) =>
        objects.UseObjectAsync(ObjectId.HoradricCubeChest, until: () => state.Inventory.Find(ItemId.HoradricCube) is not null, cancellationToken: cancellationToken);
    #endregion

    #region IObjectUseSteps
    // The same as a routine, a task of the panel's tree with the walk up to the chest and the clicks under it.
    public static Routine OpenTheCubeChest(IObjectUse objects, IGameState state, StrongBox<bool> opened) =>
        Routines.Under("opening the chest with the Horadric Cube", ObjectUses.Use(objects, ObjectId.HoradricCubeChest, opened,
            until: () => state.Inventory.Find(ItemId.HoradricCube) is not null));
    #endregion

    #region IObjectTouch
    // A stone that lights only in its turn: touched once, and asked again next round rather than clicked on now.
    public static Task<bool> TouchAStoneAsync(IObjectUse objects, IGameState state, CancellationToken cancellationToken)
    {
        bool Lit() => state.Objects.FirstOrDefault(o => o.Class == ObjectId.CairnStoneAlpha) is { Mode: not 0 };
        return objects is IObjectTouch touch
            ? touch.TouchObjectAsync(ObjectId.CairnStoneAlpha, Lit, cancellationToken)
            : objects.UseObjectAsync(ObjectId.CairnStoneAlpha, Lit, cancellationToken: cancellationToken);
    }
    #endregion

    #region IPickupReach
    public static void PickUpOnlyWhatIsClose(IPickupReach reach) => reach.PickupReach = 6;
    #endregion

    #region IQuestLoot
    public static async Task TakeTheScrollAsync(IQuestLoot loot, CancellationToken cancellationToken)
    {
        loot.KeepQuestItem(ItemId.ScrollOfInifuss);
        await loot.PickUpNearbyAsync(range: 15, cancellationToken);
    }
    #endregion
}

#region IPickupPolicy
// Takes every rune, and asks the library's rules for the rest.
public sealed class RunesToo(DefaultPickupPolicy rules) : IPickupPolicy
{
    public PickupDecision Decide(Item ground, PickupContext context) =>
        ground.IsType(ItemTypeCode.Rune) ? PickupDecision.Take : rules.Decide(ground, context);

    public static void Register(IServiceCollection services) => services
        .AddSingleton<DefaultPickupPolicy>()
        .AddSingleton<IPickupPolicy, RunesToo>();
}
#endregion
