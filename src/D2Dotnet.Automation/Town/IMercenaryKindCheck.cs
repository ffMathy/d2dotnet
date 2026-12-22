namespace D2Dotnet.Automation.Town;

// Stage 69 (step 10) of the architecture's migration: the mercenary's kind the fight checks at each tick, asked of the SampleBot's
// bot through ILegacyFight.CheckMercenaryKind (TownChores.CheckMercenaryKind, the MercenaryService's). A role, so the fight
// takes the mercenary late (Lazy: their hire and gear go through the town's shops) and its tests a fake of it.

/// <summary>Whether the mercenary beside them is of the kind their class keeps.</summary>
/// <remarks>
/// Default <see cref="MercenaryService"/>. One of your own, registered before <c>AddD2Automation</c>, reaches what
/// asks for the interface; the services that use more of the class keep the library's, unless that class is
/// registered too.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/TownRoles.cs" region="IMercenaryKindCheck"/></example>
public interface IMercenaryKindCheck
{
    /// <summary>Out of town, with the mercenary beside them for a while: whether they are of the class's kind (cheap; called often).</summary>
    void CheckMercenaryKind();
}
