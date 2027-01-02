using D2Dotnet.Game;

namespace D2Dotnet.Automation.Movement;

// Stage 29 of the architecture's migration: the shapes the copies of "teleport, else walk" took, as one request. The fire and
// lightning dodges flee (a teleport with the fight's mana too, else a straight run); the boss kite teleports far off but
// walks only to the near spot; the step back from a pack hops only when the way is longer than 4 steps; the way to a clear
// shot and round a wall walk first and teleport only when the walk did not get them there.

/// <summary>A move as <see cref="IMovement.MoveAsync"/> is asked for it.</summary>
/// <param name="To">Where to (on foot, and with every other mobility unless <see cref="CastTo"/> says otherwise).</param>
public sealed record MoveRequest(Point To)
{
    /// <summary>
    /// Where a mobility that is not a walk (a blink, a dash) goes instead of <see cref="To"/>: a teleport reaches farther
    /// than the step a walk takes (the boss kite's far spot, a hop along the path). Null: <see cref="To"/>.
    /// </summary>
    public Point? CastTo { get; init; }

    /// <summary>Out of a danger: the fight's mana spent too, the cast waited on briefly, a straight run on foot.</summary>
    public bool Fleeing { get; init; }

    /// <summary>A cast that has not moved them soon failed (null: as <see cref="Fleeing"/> says).</summary>
    public bool? Quick { get; init; }

    /// <summary>On foot a straight run, not a walk along the paths (null: as <see cref="Fleeing"/> says).</summary>
    public bool? Straight { get; init; }

    /// <summary>On foot to the very spot (behind a wall, onto the hammers' way), not to within three steps of it.</summary>
    public bool OnTheSpot { get; init; }

    /// <summary>The walk tried first, the others only when it did not get them there (a pillar in the way of a shot).</summary>
    public bool OnFootFirst { get; init; }

    /// <summary>False: only on foot (a step too short for a hop, no landing along the path).</summary>
    public bool Cast { get; init; } = true;

    /// <summary>
    /// Only mobilities of this kind are tried (stage 41: a blink out of a curse or Diablo's beam, with no walk after it as
    /// before); null: any.
    /// </summary>
    public MobilityKind? Only { get; init; }

    /// <summary>
    /// Told just before each mobility is tried (the step shown and the log line of the walk after a teleport that could
    /// not be cast, said before the walk as before).
    /// </summary>
    public Action<IMobility>? Trying { get; init; }

    /// <summary>Where <paramref name="mobility"/> goes for this request.</summary>
    public Point TargetFor(IMobility mobility)
    {
        ArgumentNullException.ThrowIfNull(mobility);
        return mobility.Kind == MobilityKind.Walk ? To : CastTo ?? To;
    }
}
