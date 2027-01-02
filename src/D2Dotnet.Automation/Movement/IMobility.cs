using D2Dotnet.Game;

namespace D2Dotnet.Automation.Movement;

// Stage 28 of the architecture's migration: section 5.3's IMobility, synchronous then like every step round it,
// and without its Plan and StepAsync: a mobility here moves to a spot in one go
// (a teleport, or a walk). The per-hop planning is the Walker's.
// Stage 61: the move is asynchronous (MoveToAsync, its waits awaited on the clock, a token passed down); nothing else changed.

/// <summary>What a move is asked with.</summary>
/// <param name="Player">The player, read now.</param>
/// <param name="Fleeing">
/// Out of a danger (fire, lightning, a curse, a boss beside them): the mana kept for the fight is spent on it too, the cast
/// waited on briefly, and on foot it is a straight run, not a walk along the paths.
/// </param>
/// <param name="Quick">
/// A cast that has not moved them soon failed (a teleport's 0.8 s, else 1.5); null: as <paramref name="Fleeing"/> says.
/// </param>
/// <param name="Straight">
/// On foot, a straight run at the spot (force move), not a walk along the level's paths; null: as
/// <paramref name="Fleeing"/> says.
/// </param>
public readonly record struct MoveContext(MainPlayer Player, bool Fleeing = false, bool? Quick = null, bool? Straight = null)
{
    // (Stage 29 of the architecture's migration: the fight's copies of "teleport, else walk" cast quick without fleeing (the step
    // back from a pack, the way to a clear shot) and run straight without fleeing; fleeing alone said both before.)

    /// <summary>On foot to the very spot, a step off it at most: a straight run to somewhere further off is there three steps short of it otherwise.</summary>
    public bool OnTheSpot { get; init; }

    /// <summary>True when a cast that has not moved them soon failed.</summary>
    public bool IsQuick => Quick ?? Fleeing;

    /// <summary>True when on foot it is a straight run, not a walk along the paths.</summary>
    public bool IsStraight => Straight ?? Fleeing;
}

/// <summary>A way to move. Several are registered; the highest score that can be used wins.</summary>
/// <remarks>
/// <see cref="WalkMobility"/> always; <see cref="TeleportMobility"/> whenever the character has Teleport and the mana for it. A
/// class without Teleport moves on foot with no class code.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/MovementRoles.cs" region="IMobility"/></example>
public interface IMobility
{
    /// <summary>What kind of move it makes.</summary>
    MobilityKind Kind { get; }

    /// <summary>The skills it casts (none on foot).</summary>
    IReadOnlyList<SkillId> RequiredSkills { get; }

    /// <summary>True when it crosses walls the map holds closed (a hidden wall, the moat).</summary>
    bool CanCrossHiddenWalls { get; }

    /// <summary>True when it can be used now.</summary>
    bool CanUse(MoveContext context);

    /// <summary>
    /// True when the character has what it takes to use it (its skills, the mana for one use) wherever the character stands: a question asked
    /// ahead of going somewhere, in a town too (where <see cref="CanUse"/> says no, as nothing is cast there).
    /// </summary>
    bool Has(MainPlayer player);

    /// <summary>How much it is preferred over the others to <paramref name="to"/> (the highest usable wins).</summary>
    double Score(MoveContext context, Point to);

    /// <summary>Moves them to <paramref name="to"/>; true once the character has got there, or moved.</summary>
    Task<bool> MoveToAsync(MoveContext context, Point to, CancellationToken cancellationToken = default);
}
