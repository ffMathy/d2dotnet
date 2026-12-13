namespace D2Dotnet.Automation.Navigation;

// Stage 69 (step 15) of docs/architecture.md: the WaypointTraveler's waypoint taken where she stands, as the quests ask it. A role of its own so the quests' tests fake it (convention (d), as
// IRoomMaker and ICarriedItems at steps 13 and 14): the quests took it from the SampleBot's bot through ILegacyQuestSteps.

/// <summary>The waypoint where she stands taken.</summary>
public interface IWaypointActivation
{
    /// <summary>The waypoint where she stands taken (activated), when there is one.</summary>
    Task ActivateWaypointHereAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// The waypoint where she stands activated (<paramref name="force"/>: even when it is on record); false when it could
    /// not be (stage 69, step 16: the WaypointTraveler's, which the act quests took through ILegacyActQuests).
    /// </summary>
    Task<bool> ActivateWaypointAsync(bool force, CancellationToken cancellationToken = default);
}
