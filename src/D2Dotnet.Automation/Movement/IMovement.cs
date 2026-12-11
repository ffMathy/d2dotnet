using D2Dotnet.Game;

namespace D2Dotnet.Automation.Movement;

// Stage 28 of docs/architecture.md: section 5.3's IMovement, synchronous like every step round it until the steps turn
// asynchronous (MoveToAsync and EscapeAsync then). Stage 29 replaced the copies of "teleport, else walk" with it: the
// quest's MoveTo and the fire and lightning dodges with MoveTo and Escape, the fight's other shapes with Move.

/// <summary>
/// Moves to a spot with the best usable mobility; replaces the copies of "teleport, else walk". <see cref="Escape"/> is
/// the dodge form: a blink if possible, else a straight run.
/// </summary>
public interface IMovement
{
    /// <summary>True when a mobility of <paramref name="kind"/> can be used now.</summary>
    bool Can(MobilityKind kind);

    /// <summary>Moves to <paramref name="to"/>: a teleport there (across water when need be), else a walk along the paths.</summary>
    bool MoveTo(Point to);

    /// <summary>Gets out to <paramref name="to"/>: a teleport there with the fight's mana too, else a straight run.</summary>
    bool Escape(Point to);

    /// <summary>
    /// Moves as <paramref name="request"/> asks: the usable mobilities best first (the walk first when asked), the next
    /// tried when one did not move her.
    /// </summary>
    /// <returns>The kind of the mobility that moved her; null when none did.</returns>
    MobilityKind? Move(MoveRequest request);
}
