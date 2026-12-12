namespace D2Dotnet.Automation.Interaction;

// Stage 69 (step 11) of docs/architecture.md: the pick-up on the way the walk's loot errand asked of the SampleBot's bot
// through ILegacyWalk.PickUpNearbyAsync (the LootCollector's, within its default range). A role, so the walk's tests note
// the pick-up rather than run it.

/// <summary>Picks up what is worth it near her.</summary>
public interface INearbyLoot
{
    /// <summary>Picks up what is worth it nearby.</summary>
    /// <param name="cancellationToken">Ends the waits early.</param>
    Task PickUpNearbyAsync(CancellationToken cancellationToken = default);
}
