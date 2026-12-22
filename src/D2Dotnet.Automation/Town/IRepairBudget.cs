namespace D2Dotnet.Automation.Town;

// Stage 69 (step 13) of the architecture's migration: whether a repairs trip pays, as the town trips ask it (was
// ILegacyInteraction.RepairsAffordable, the SampleBot's Repairs.RepairsAffordable). A small role, as ITownHealer was, so the
// town trips' tests answer it without the smith, the shops and the gold the RepairService takes; the RepairService
// implements it.

/// <summary>Whether a trip to town for repairs could pay for them.</summary>
/// <remarks>
/// Default <see cref="RepairService"/>. One of your own, registered before <c>AddD2Automation</c>, reaches what
/// asks for the interface; the services that use more of the class keep the library's, unless that class is
/// registered too.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/TownRoles.cs" region="IRepairBudget"/></example>
public interface IRepairBudget
{
    /// <summary>
    /// True when a trip for repairs can pay: more gold (carried and stashed) than when the smith last did not repair, and
    /// not while gold farming once they have not.
    /// </summary>
    bool RepairsAffordable();
}
