using D2Dotnet.Game;

namespace D2Dotnet.Automation.Movement;

// Stage 28 of docs/architecture.md: section 5.3's IMobility, synchronous like every step round it until the steps turn
// asynchronous (as IUnitTargeter is), and without its Plan and StepAsync yet: a mobility here moves to a spot in one go
// (a teleport, or a walk). The per-hop planning stays the Walker's until stage 30.

/// <summary>What a move is asked with.</summary>
/// <param name="Player">The player, read now.</param>
/// <param name="Fleeing">
/// Out of a danger (fire, lightning, a curse, a boss beside her): the mana kept for the fight is spent on it too, the cast
/// waited on briefly, and on foot it is a straight run, not a walk along the paths.
/// </param>
public readonly record struct MoveContext(MainPlayer Player, bool Fleeing = false);

/// <summary>A way to move. Several are registered; the highest score that can be used wins.</summary>
/// <remarks>
/// <see cref="WalkMobility"/> always; <see cref="TeleportMobility"/> whenever she has Teleport and the mana for it. A
/// class without Teleport moves on foot with no class code.
/// </remarks>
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

    /// <summary>How much it is preferred over the others to <paramref name="to"/> (the highest usable wins).</summary>
    double Score(MoveContext context, Point to);

    /// <summary>Moves her to <paramref name="to"/>; true once she has got there, or moved.</summary>
    bool MoveTo(MoveContext context, Point to);
}
