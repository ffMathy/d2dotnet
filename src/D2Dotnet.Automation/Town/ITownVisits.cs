
namespace D2Dotnet.Automation.Town;

// Stage 69 (step 13) of the architecture's migration: the town visit as the town's roles ask it (was ILegacyInteraction's
// SellingVisitAsync, the SampleBot's VisitTownAsync(TownVisitProfile.Selling, NewUi())). The one call left from L3 up to
// the town routine (L4): a role interface of the town that the routine's side implements, a plugin the layering rule
// allows. Step 18: the library's town visit implements it (Activities.TownTasks, registered by the host that builds it).

/// <summary>A visit to town: the steps of a <see cref="TownVisitProfile"/> run in order (the loot sold, gear seen to...).</summary>
/// <remarks>
/// Default <see cref="D2Dotnet.Automation.Activities.TownTasks"/>. Register one of your own before
/// <c>AddD2Automation</c>, and every consumer takes it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/TownRoles.cs" region="ITownVisits"/></example>
public interface ITownVisits
{
    /// <summary>Makes a town visit of <paramref name="profile"/>'s steps, in her act's town.</summary>
    /// <param name="profile">Which steps the visit runs (<see cref="TownVisitProfile.Selling"/>: the loot sold, nothing else).</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    Task VisitAsync(TownVisitProfile profile, CancellationToken cancellationToken = default);
}

/// <summary>A town visit of <see cref="Profile"/>'s steps, in her act's town.</summary>
/// <param name="Profile">Which steps the visit runs.</param>
/// <remarks>No panel words of its own: the visit opens "the town chores" with its chores under it.</remarks>
public sealed record VisitTown(TownVisitProfile Profile);
