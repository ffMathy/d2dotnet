using D2Dotnet.Game;

namespace D2Dotnet.Automation.Interaction;

// Stage 69 (step 15) of docs/architecture.md: the LootCollector's pick-up within a range and the quest items it keeps. A role of its own so the quests' tests fake it (convention (d), as
// IRoomMaker and ICarriedItems at steps 13 and 14): the quests took it from the SampleBot's bot through ILegacyQuestSteps.

/// <summary>The pick-up as the quests ask it: what lies within a range, and the quest items kept.</summary>
public interface IQuestLoot
{
    /// <summary>Keeps <paramref name="item"/> as a quest item: picked up wherever it lies, never sold or dropped.</summary>
    void KeepQuestItem(ItemId item);

    /// <summary>Picks up the potions, gold and quest items on the ground within <paramref name="range"/>, nearest first.</summary>
    Task PickUpNearbyAsync(int range = 15, CancellationToken cancellationToken = default);
}
