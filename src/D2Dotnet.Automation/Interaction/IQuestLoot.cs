using D2Dotnet.Game;

namespace D2Dotnet.Automation.Interaction;

// Stage 69 (step 15) of the architecture's migration: the LootCollector's pick-up within a range and the quest items it keeps. A role of its own so the quests' tests fake it (convention (d), as
// IRoomMaker and ICarriedItems at steps 13 and 14): the quests took it from the SampleBot's bot through ILegacyQuestSteps.

/// <summary>The pick-up as the quests ask it: what lies within a range, and the quest items kept.</summary>
/// <remarks>
/// Default <see cref="LootCollector"/>. One of your own, registered before <c>AddD2Automation</c>, reaches what
/// asks for the interface; the services that use more of the class keep the library's, unless that class is
/// registered too.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/InteractionRoles.cs" region="IQuestLoot"/></example>
public interface IQuestLoot
{
    /// <summary>Keeps <paramref name="item"/> as a quest item: picked up wherever it lies, never sold or dropped.</summary>
    void KeepQuestItem(ItemId item);

    /// <summary>Picks up the potions, gold and quest items on the ground within <paramref name="range"/>, nearest first.</summary>
    Task PickUpNearbyAsync(int range = 15, CancellationToken cancellationToken = default);
}
