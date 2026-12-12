namespace D2Dotnet.Automation.Town;

// Stage 32 of docs/architecture.md: what the travel (Navigation.Traveler's legs) asks of the town portals, which it
// called on the SampleBot's bot (TownPortals, TownPortalHome, TakePortalBack and ForgetPortal). TownPortalService is it.
// Stage 63: the trips are asynchronous (TownPortalHomeAsync, TakePortalBackAsync), as the portals' waits are.

/// <summary>The town portal trips a journey takes: home by one, back through the one she came home by.</summary>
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
