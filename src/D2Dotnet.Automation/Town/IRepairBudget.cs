namespace D2Dotnet.Automation.Town;

// Stage 69 (step 13) of docs/architecture.md: whether a repairs trip pays, as the town trips ask it (was
// ILegacyInteraction.RepairsAffordable, the SampleBot's Repairs.RepairsAffordable). A small role, as ITownHealer is, so the
// town trips' tests answer it without the smith, the shops and the gold the RepairService takes; the RepairService
// implements it.

/// <summary>Whether a trip to town for repairs could pay for them.</summary>
public interface IRepairBudget
{
    /// <summary>
    /// True when a trip for repairs can pay: more gold (carried and stashed) than when the smith last did not repair, and
    /// not while gold farming once he has not.
    /// </summary>
    bool RepairsAffordable();
}
