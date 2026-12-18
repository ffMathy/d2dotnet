using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Steps.Routines;

namespace D2Dotnet.Automation.Town;

// Stage 32 of the architecture's migration: what the travel (Navigation.Traveler's legs) asks of the town portals, which it
// called on the SampleBot's bot (TownPortals, TownPortalHome, TakePortalBack and ForgetPortal). TownPortalService is it.
// Stage 63: the trips are asynchronous (TownPortalHomeAsync, TakePortalBackAsync), as the portals' waits are.

/// <summary>The town portal trips a journey takes: home by one, back through the one she came home by.</summary>
/// <remarks>
/// Default <see cref="TownPortalService"/>. One of your own, registered before <c>AddD2Automation</c>, reaches what
/// asks for the interface; the services that use more of the class keep the library's, unless that class is
/// registered too.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/TownRoles.cs" region="ITownPortalTrips"/></example>
public interface ITownPortalTrips
{
    /// <summary>The town portal scrolls carried: the Tome of Town Portal's charges and loose scrolls.</summary>
    int ScrollsCarried();

    /// <summary>
    /// Opens a town portal (a right click on the Tome of Town Portal, else a scroll) and steps through it: false when
    /// there is no scroll, or the portal did not take the player to town.
    /// </summary>
    Task<bool> TownPortalHomeAsync(string why, CancellationToken cancellationToken = default);

    /// <summary>
    /// From town, goes back through the town portal the character came home by, when its area is the destination or
    /// on the way to it. False when there is no such portal.
    /// </summary>
    Task<bool> TakePortalBackAsync(AreaId destination, CancellationToken cancellationToken = default);

    /// <summary>Forgets the way back through the town portal (it leads somewhere too dangerous).</summary>
    void ForgetPortal();
}

/// <summary>An <see cref="ITownPortalTrips"/> whose trips are routines (.claude/rules/flow-and-interrupts.md).</summary>
/// <remarks>
/// <see cref="ITownPortalTrips"/> shipped, so the routines are this interface's (the <see cref="TownPortalService"/> is
/// one). A journey nests them through <see cref="PortalTrips"/>, so the trip's steps ("opening a town portal", "through the
/// town portal") show under it and it can be ended between them.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/TownRoles.cs" region="ITownPortalTripsSteps"/></example>
public interface ITownPortalTripsSteps : ITownPortalTrips
{
    /// <summary><see cref="ITownPortalTrips.TownPortalHomeAsync"/> as a routine: whether she got home put in <paramref name="home"/>.</summary>
    /// <param name="why">Why she goes (the task of the panel's tree).</param>
    /// <param name="home">Whether the portal took her to town.</param>
    Routine Home(string why, StrongBox<bool> home);

    /// <summary><see cref="ITownPortalTrips.TakePortalBackAsync"/> as a routine: whether she went back put in <paramref name="back"/>.</summary>
    /// <param name="destination">Where her journey goes.</param>
    /// <param name="back">Whether she went back through it.</param>
    Routine Back(AreaId destination, StrongBox<bool> back);
}

/// <summary>Town portal trips as routines, of any <see cref="ITownPortalTrips"/>.</summary>
public static class PortalTrips
{
    /// <summary>Home by a town portal: <paramref name="trips"/>' routine, or one step that awaits its task.</summary>
    /// <param name="trips">The trips.</param>
    /// <param name="why">Why she goes.</param>
    /// <param name="home">Whether the portal took her to town.</param>
    public static Routine Home(ITownPortalTrips trips, string why, StrongBox<bool> home)
    {
        ArgumentNullException.ThrowIfNull(trips);
        ArgumentNullException.ThrowIfNull(home);
        return trips is ITownPortalTripsSteps steps
            ? steps.Home(why, home)
            : Routines.Do(why, async cancellationToken => home.Value = await trips.TownPortalHomeAsync(why, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>Back through the portal she came home by: <paramref name="trips"/>' routine, or one step that awaits its task.</summary>
    /// <param name="trips">The trips.</param>
    /// <param name="destination">Where her journey goes.</param>
    /// <param name="back">Whether she went back through it.</param>
    public static Routine Back(ITownPortalTrips trips, AreaId destination, StrongBox<bool> back)
    {
        ArgumentNullException.ThrowIfNull(trips);
        ArgumentNullException.ThrowIfNull(back);
        return trips is ITownPortalTripsSteps steps
            ? steps.Back(destination, back)
            : Routines.Do("", async cancellationToken => back.Value = await trips.TakePortalBackAsync(destination, cancellationToken).ConfigureAwait(false));
    }
}
