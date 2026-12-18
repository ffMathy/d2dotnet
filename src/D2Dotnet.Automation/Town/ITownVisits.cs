using D2Dotnet.Automation.Steps.Routines;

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

/// <summary>An <see cref="ITownVisits"/> whose visit is a routine (.claude/rules/flow-and-interrupts.md).</summary>
/// <remarks>
/// <see cref="ITownVisits"/> shipped, so the routine is this interface's (the library's town visit is one). What goes to
/// town for a visit (a trip to sell) nests it through <see cref="TownVisits.Of"/>, so "the town chores" and each chore
/// show under the trip.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/TownRoles.cs" region="ITownVisitsSteps"/></example>
public interface ITownVisitsSteps : ITownVisits
{
    /// <summary>The visit of <paramref name="profile"/>'s steps as a routine.</summary>
    /// <param name="profile">Which steps the visit runs.</param>
    Routine Visit(TownVisitProfile profile);
}

/// <summary>Town visits as routines, of any <see cref="ITownVisits"/>.</summary>
public static class TownVisits
{
    /// <summary>The visit of <paramref name="visits"/> as a routine: its own, or one step that awaits its task.</summary>
    /// <param name="visits">Who makes the visit.</param>
    /// <param name="profile">Which steps the visit runs.</param>
    public static Routine Of(ITownVisits visits, TownVisitProfile profile)
    {
        ArgumentNullException.ThrowIfNull(visits);
        return visits is ITownVisitsSteps steps
            ? steps.Visit(profile)
            : Routines.Do("the town chores", cancellationToken => visits.VisitAsync(profile, cancellationToken));
    }
}
