namespace D2Dotnet.Automation.Movement;

// Stage 69 (step 10) of the architecture's migration: the walk straight at a spot the fight's tactics (Approach, AvoidRetaliation,
// ClearLine, NoDamageReposition) asked of the SampleBot's bot through ILegacyFight.MoveToAsync (Bot.Walking.MoveToAsync,
// the WalkMobility's). A role, so their tests and the golden replay of the tactics note the walk rather than press keys.

/// <summary>Runs straight at a spot (force move) for a moment.</summary>
/// <remarks>
/// Default <see cref="WalkMobility"/>. One of your own, registered before <c>AddD2Automation</c>, reaches what asks
/// for the interface; the services that use more of the class keep the library's, unless that class is registered
/// too.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/MovementRoles.cs" region="IStraightWalk"/></example>
public interface IStraightWalk
{
    /// <summary>Runs straight at <paramref name="point"/>: true once there, or nearer; false when the character did not move.</summary>
    /// <param name="point">Where to.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    Task<bool> MoveToAsync(Point point, CancellationToken cancellationToken);
}
