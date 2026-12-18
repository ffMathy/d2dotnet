namespace D2Dotnet.Automation.Survival;

// Stage 69 (step 11) of the architecture's migration: the belt refilled on the way, which the walk's errand asked of the SampleBot's
// bot through ILegacyWalk.RefillBeltWhenQuietAsync (the BeltRefiller's). A role, so the walk's tests note it rather than
// move potions.

/// <summary>Refills the belt from the inventory when it is quiet.</summary>
/// <remarks>
/// Default <see cref="BeltRefiller"/>. One of your own, registered before <c>AddD2Automation</c>, reaches what asks
/// for the interface; the services that use more of the class keep the library's, unless that class is registered
/// too.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/SurvivalRoles.cs" region="IBeltRefill"/></example>
public interface IBeltRefill
{
    /// <summary>Refills the belt from the inventory when no monster is near.</summary>
    /// <param name="cancellationToken">Ends the waits early.</param>
    Task RefillBeltWhenQuietAsync(CancellationToken cancellationToken = default);
}
