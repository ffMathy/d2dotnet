namespace D2Dotnet.Automation.Interaction;

// Stage 69 (step 17) of docs/architecture.md: a role of its own so the gold farming's tests fake it (convention (d), as at
// steps 15 and 16); the gold farming set it on the SampleBot's bot through ILegacyFarming. The LootCollector implements it.

/// <summary>How far off items are gone for on the way.</summary>
public interface IPickupReach
{
    /// <summary>How far off items are gone for on the way (wider while gold farming).</summary>
    int PickupReach { get; set; }
}
