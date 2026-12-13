namespace D2Dotnet.Automation.Town;

// Stage 69 (step 13) of docs/architecture.md: the town visit as the town's roles ask it (was ILegacyInteraction's
// SellingVisitAsync, the SampleBot's VisitTownAsync(TownVisitProfile.Selling, NewUi())). The one call left from L3 up to
// the town routine (L4): a role interface of the town that the routine's side implements, a plugin the layering rule
// allows. Step 18: the library's town visit implements it (Activities.TownTasks, registered by the host that builds it).

/// <summary>A visit to town: the steps of a <see cref="TownVisitProfile"/> run in order (the loot sold, gear seen to...).</summary>
public interface ITownVisits
{
    /// <summary>Makes a town visit of <paramref name="profile"/>'s steps, in her act's town.</summary>
    /// <param name="profile">Which steps the visit runs (<see cref="TownVisitProfile.Selling"/>: the loot sold, nothing else).</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    Task VisitAsync(TownVisitProfile profile, CancellationToken cancellationToken = default);
}
