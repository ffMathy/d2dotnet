namespace D2Dotnet.Automation.Interaction;

// Stage 69 (step 11) of the architecture's migration: the chests and shrines on the way the walk's errand asked of the SampleBot's
// bot through ILegacyWalk.UseNearbyObjectsAsync (the ShrineUser's). A role, so the walk's tests note them rather than use them.

/// <summary>Opens the chests and uses the shrines near them.</summary>
/// <remarks>
/// Default <see cref="ShrineUser"/>. Register one of your own before <c>AddD2Automation</c>, and every consumer
/// takes it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/InteractionRoles.cs" region="INearbyObjects"/></example>
public interface INearbyObjects
{
    /// <summary>Opens the chests and uses the shrines nearby (the shrines alone with <paramref name="shrinesOnly"/>).</summary>
    /// <param name="shrinesOnly">The shrines alone, no chest.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    Task UseNearbyObjectsAsync(bool shrinesOnly, CancellationToken cancellationToken = default);
}
