using D2Dotnet.Game;

namespace D2Dotnet.Automation.Town;

// Stage 69 (step 16) of the architecture's migration: a role of its own so the act quests' tests fake it (convention (d), as at
// step 15); the act quests took it from the SampleBot's bot through ILegacyActQuests.

/// <summary>Their town portal opened where the character stands, and taken back from town.</summary>
/// <remarks>
/// Default <see cref="TownPortalService"/>. One of your own, registered before <c>AddD2Automation</c>, reaches what
/// asks for the interface; the services that use more of the class keep the library's, unless that class is
/// registered too.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/TownRoles.cs" region="ITownPortalHere"/></example>
public interface ITownPortalHere
{
    /// <summary>Opens a town portal where the character stands; false when none opened.</summary>
    Task<bool> OpenPortalHereAsync(CancellationToken cancellationToken = default);

    /// <summary>From town, back through their portal to <paramref name="area"/> when it leads there; false when the character did not go.</summary>
    Task<bool> ReturnThroughPortalAsync(AreaId area, CancellationToken cancellationToken = default);
}
