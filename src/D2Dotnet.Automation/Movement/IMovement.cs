using D2Dotnet.Game;

namespace D2Dotnet.Automation.Movement;

// Stage 28 of the architecture's migration: section 5.3's IMovement, synchronous then like every step round it
// (asynchronous since stage 61, below). Stage 29 replaced the copies of "teleport, else walk" with it: the
// quest's MoveTo and the fire and lightning dodges with MoveTo and Escape, the fight's other shapes with Move. Stage 41
// turned the Teleport branches into capability questions: Can(kind, context) for them as a rule read them (the fight's
// gates, the walk's hops), Has for a question asked ahead (the moat, asked in town), RequiredSkills for the keys bound.
// Stage 61: the moves are asynchronous (MoveToAsync, EscapeAsync, MoveAsync); the questions stay synchronous.

/// <summary>
/// Moves to a spot with the best usable mobility; replaces the copies of "teleport, else walk". <see cref="EscapeAsync"/> is
/// the dodge form: a blink if possible, else a straight run.
/// </summary>
/// <remarks>
/// Default <see cref="DefaultMovement"/>, over the registered <see cref="IMobility"/> list: replace the list to
/// change how the character moves, this to change how one is chosen.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/MovementRoles.cs" region="IMovement"/></example>
public interface IMovement
{
    /// <summary>True when a mobility of <paramref name="kind"/> can be used now.</summary>
    bool Can(MobilityKind kind);

    /// <summary>
    /// True when a mobility of <paramref name="kind"/> can be used as <paramref name="context"/> has them (them as the
    /// caller read them; fleeing: the fight's mana spent too).
    /// </summary>
    bool Can(MobilityKind kind, MoveContext context);

    /// <summary>
    /// True when the character has a mobility of <paramref name="kind"/> (its skills and the mana for one use) wherever the character stands:
    /// asked ahead of going somewhere, in a town too, where nothing can be cast.
    /// </summary>
    bool Has(MobilityKind kind);

    /// <summary>The skills their ways of moving cast, to bind to keys (Teleport); none when the character only walks.</summary>
    IReadOnlyList<SkillId> RequiredSkills { get; }

    /// <summary>Moves to <paramref name="to"/>: a teleport there (across water when need be), else a walk along the paths.</summary>
    Task<bool> MoveToAsync(Point to, CancellationToken cancellationToken = default);

    /// <summary>Gets out to <paramref name="to"/>: a teleport there with the fight's mana too, else a straight run.</summary>
    Task<bool> EscapeAsync(Point to, CancellationToken cancellationToken = default);

    /// <summary>
    /// Moves as <paramref name="request"/> asks: the usable mobilities best first (the walk first when asked), the next
    /// tried when one did not move them.
    /// </summary>
    /// <returns>The kind of the mobility that moved them; null when none did.</returns>
    Task<MobilityKind?> MoveAsync(MoveRequest request, CancellationToken cancellationToken = default);
}
