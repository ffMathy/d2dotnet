using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Steps.Routines;
namespace D2Dotnet.Automation.Navigation;

// Stage 69 (step 15) of the architecture's migration: the WaypointTraveler's waypoint taken where the character stands, as the quests ask it. A role of its own so the quests' tests fake it (convention (d), as
// IRoomMaker and ICarriedItems at steps 13 and 14): the quests took it from the SampleBot's bot through ILegacyQuestSteps.

/// <summary>The waypoint where the character stands taken.</summary>
/// <remarks>
/// Default <see cref="WaypointTraveler"/>. One of your own, registered before <c>AddD2Automation</c>, reaches what
/// asks for the interface; the services that use more of the class keep the library's, unless that class is
/// registered too.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/MovementRoles.cs" region="IWaypointActivation"/></example>
public interface IWaypointActivation
{
    /// <summary>The waypoint where the character stands taken (activated), when there is one.</summary>
    Task ActivateWaypointHereAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// The waypoint where the character stands activated (<paramref name="force"/>: even when it is on record); false when it could
    /// not be (stage 69, step 16: the WaypointTraveler's, which the act quests took through ILegacyActQuests).
    /// </summary>
    Task<bool> ActivateWaypointAsync(bool force, CancellationToken cancellationToken = default);
}
