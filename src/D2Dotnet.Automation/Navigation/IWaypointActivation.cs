using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Steps.Routines;
namespace D2Dotnet.Automation.Navigation;

// Stage 69 (step 15) of the architecture's migration: the WaypointTraveler's waypoint taken where she stands, as the quests ask it. A role of its own so the quests' tests fake it (convention (d), as
// IRoomMaker and ICarriedItems at steps 13 and 14): the quests took it from the SampleBot's bot through ILegacyQuestSteps.

/// <summary>The waypoint where she stands taken.</summary>
/// <remarks>
/// Default <see cref="WaypointTraveler"/>. One of your own, registered before <c>AddD2Automation</c>, reaches what
/// asks for the interface; the services that use more of the class keep the library's, unless that class is
/// registered too.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/MovementRoles.cs" region="IWaypointActivation"/></example>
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

/// <summary>An <see cref="IWaypointActivation"/> whose activation is a routine (.claude/rules/flow-and-interrupts.md).</summary>
/// <remarks>
/// <see cref="IWaypointActivation"/> shipped, so the routine is this interface's (the <see cref="WaypointTraveler"/> is
/// one). A journey or a quest nests it through <see cref="WaypointActivations.Activate"/>: the walk to the waypoint and its
/// click show under what she is doing.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/MovementRoles.cs" region="IWaypointActivationSteps"/></example>
public interface IWaypointActivationSteps : IWaypointActivation
{
    /// <summary>The waypoint where she stands activated, as a routine (<paramref name="force"/>: even when it is on record).</summary>
    /// <param name="force">Whether one already on record is clicked again.</param>
    /// <param name="activated">Set true when it is on record afterwards.</param>
    Routine Activate(bool force, StrongBox<bool> activated);
}

/// <summary>Waypoint activations as routines, of any <see cref="IWaypointActivation"/>.</summary>
public static class WaypointActivations
{
    /// <summary>
    /// The activation: <paramref name="waypoints"/>' routine, or one step that awaits its task (unforced, its
    /// <see cref="IWaypointActivation.ActivateWaypointHereAsync"/>, which leaves <paramref name="activated"/> as it was).
    /// </summary>
    /// <param name="waypoints">Who activates.</param>
    /// <param name="force">Whether one already on record is clicked again.</param>
    /// <param name="activated">Set true when it is on record afterwards.</param>
    public static Routine Activate(IWaypointActivation waypoints, bool force, StrongBox<bool> activated)
    {
        ArgumentNullException.ThrowIfNull(waypoints);
        ArgumentNullException.ThrowIfNull(activated);
        return waypoints is IWaypointActivationSteps steps
            ? steps.Activate(force, activated)
            // (Unforced, the activation on the way, which tells nothing back: the box is left as it was.)
            : force ? Routines.Do("taking the waypoint here", async cancellationToken => activated.Value = await waypoints.ActivateWaypointAsync(true, cancellationToken).ConfigureAwait(false))
            : Routines.Do("taking the waypoint here", waypoints.ActivateWaypointHereAsync);
    }
}
