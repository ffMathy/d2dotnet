namespace D2Dotnet.Automation.Interaction;

// Stage 69 (step 11) of the architecture's migration: the pick-up on the way the walk's loot errand asked of the SampleBot's bot
// through ILegacyWalk.PickUpNearbyAsync (the LootCollector's, within its default range). A role, so the walk's tests note
// the pick-up rather than run it.

/// <summary>Picks up what is worth it near them.</summary>
/// <remarks>
/// Default <see cref="LootCollector"/>, which asks the <see cref="IPickupPolicy"/> about each item. One of your
/// own, registered before <c>AddD2Automation</c>, reaches what asks for the interface; the services that use more
/// of the class keep the library's, unless that class is registered too.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/InteractionRoles.cs" region="INearbyLoot"/></example>
public interface INearbyLoot
{
    /// <summary>Picks up what is worth it nearby.</summary>
    /// <param name="cancellationToken">Ends the waits early.</param>
    Task PickUpNearbyAsync(CancellationToken cancellationToken = default);
}
