using D2Dotnet.Game;

namespace D2Dotnet.Automation.Town;

// Stage 69 (step 16) of docs/architecture.md: a role of its own so the act quests' tests fake it (convention (d), as at
// step 15); the act quests took it from the SampleBot's bot through ILegacyActQuests.

/// <summary>Her town portal opened where she stands, and taken back from town.</summary>
public interface ITownPortalHere
{
    /// <summary>Opens a town portal where she stands; false when none opened.</summary>
    Task<bool> OpenPortalHereAsync(CancellationToken cancellationToken = default);

    /// <summary>From town, back through her portal to <paramref name="area"/> when it leads there; false when she did not go.</summary>
    Task<bool> ReturnThroughPortalAsync(AreaId area, CancellationToken cancellationToken = default);
}
