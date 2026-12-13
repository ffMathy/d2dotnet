namespace D2Dotnet.Automation.Interaction;

// Stage 69 (step 17) of docs/architecture.md: a role of its own so the gold farming's tests fake it (convention (d), as at
// steps 15 and 16); the gold farming set it on the SampleBot's bot through ILegacyFarming. The ShrineUser implements it.

/// <summary>How far off a chest is gone to on the way.</summary>
public interface IObjectReach
{
    /// <summary>How far off a chest or shrine is gone to on the way (farther while gold farming: chests are loot).</summary>
    int ObjectReach { get; set; }
}
