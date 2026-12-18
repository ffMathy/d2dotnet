namespace D2Dotnet.Automation.Interaction;

// Stage 69 (step 17) of the architecture's migration: a role of its own so the gold farming's tests fake it (convention (d), as at
// steps 15 and 16); the gold farming set it on the SampleBot's bot through ILegacyFarming. The LootCollector implements it.

/// <summary>How far off items are gone for on the way.</summary>
/// <remarks>
/// Default <see cref="LootCollector"/>. One of your own, registered before <c>AddD2Automation</c>, reaches what
/// asks for the interface; the services that use more of the class keep the library's, unless that class is
/// registered too.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/InteractionRoles.cs" region="IPickupReach"/></example>
public interface IPickupReach
{
    /// <summary>How far off items are gone for on the way (wider while gold farming).</summary>
    int PickupReach { get; set; }
}
