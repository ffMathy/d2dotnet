
namespace D2Dotnet.Automation.Town;

// Stage 69 (step 13) of the architecture's migration: the town visit as the town's roles ask it (was ILegacyInteraction's
// SellingVisitAsync, the SampleBot's VisitTownAsync(TownVisitProfile.Selling, NewUi())). The one call left from L3 up to
// the town routine (L4): a role interface of the town that the routine's side implements, a plugin the layering rule
// allows. Step 18: the library's town visit implements it (Activities.TownTasks, registered by the host that builds it).
// 18 December 2026: the interface, which only made the visit, is gone; the visit is this command, sent through
// Wolverine's IMessageBus, its handler (VisitTownHandler) beside TownTasks.

/// <summary>A town visit of <see cref="Profile"/>'s steps, in their act's town.</summary>
/// <param name="Profile">Which steps the visit runs.</param>
/// <remarks>Sent through Wolverine's <c>IMessageBus</c>: <c>await bus.InvokeAsync(new VisitTown(TownVisitProfile.Selling), cancellationToken)</c>. No panel words of its own: the visit opens "the town chores" with its chores under it.</remarks>
/// <example><code source="../../../docs/samples/Roles/TownRoles.cs" region="VisitTown"/></example>
public sealed record VisitTown(TownVisitProfile Profile);
