using D2Dotnet.Automation.Steps.Routines;

namespace D2Dotnet.Automation.Navigation;

// Stage 30 of the architecture's migration (.claude/rules/roles-and-registration.md): the chores WalkToCore ran inline at each step (the fight on the way,
// the pick-up, the chests and shrines, the belt) are interjections, run by the InterjectionRunner in the same order and
// at the same point. Synchronous like every step round them (stage 28's departure), so Run, not RunAsync.
// Stage 61: RunAsync, as section 5.5 has it, now that the walk that runs them is asynchronous.

/// <summary>A side errand at a safe point of a walk, run to completion; never started again while it runs.</summary>
/// <remarks>
/// Defaults by <see cref="Priority"/>: <see cref="OncomingThreatInterjection"/> (100: fought before anything else, the
/// River of Flame fix, then the fight on the way), <see cref="LootInterjection"/> (200), <see cref="ShrineAndChestInterjection"/>
/// (300), <see cref="BeltRefillInterjection"/> (400, when not travelling by teleport) and <see cref="PointSpendInterjection"/>
/// (500, a new level's points once no monster is near).
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/MovementRoles.cs" region="IInterjection"/></example>
public interface IInterjection
{
    /// <summary>Lower runs first.</summary>
    int Priority { get; }

    /// <summary>True when it has something to do at this point (asked just before it would run).</summary>
    bool Wants(InterjectionContext context);

    /// <summary>Does the errand.</summary>
    Task RunAsync(InterjectionContext context, CancellationToken cancellationToken = default);
}
