namespace D2Dotnet.Automation.Town;

// Stage 32 of the architecture's migration: what the travel (Navigation.Traveler's legs) asks of the town portals, which it
// called on the SampleBot's bot (TownPortals, TownPortalHome, TakePortalBack and ForgetPortal). TownPortalService is it.
// Stage 63: the trips are asynchronous (TownPortalHomeAsync, TakePortalBackAsync), as the portals' waits are.
// 18 December 2026: the trips are the commands TakePortalHome and TakePortalBack, sent through Wolverine's IMessageBus; the
// role keeps the reads (the scrolls carried) and forgetting the portal.

/// <summary>
/// What a journey reads of their town portals: the scrolls carried, and the way back forgotten. The trips themselves are the
/// commands <see cref="TakePortalHome"/> and <see cref="TakePortalBack"/>.
/// </summary>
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

    /// <summary>Forgets the way back through the town portal (it leads somewhere too dangerous).</summary>
    void ForgetPortal();
}
