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
/// (300) and <see cref="BeltRefillInterjection"/> (400, when not travelling by teleport).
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

/// <summary>An <see cref="IInterjection"/> as a routine: a mark before each of its steps (.claude/rules/flow-and-interrupts.md).</summary>
/// <remarks>
/// <see cref="IInterjection"/> shipped, so its routine is this interface's. The <see cref="InterjectionRunner"/> nests
/// <see cref="Run"/> into the walk's own routine, so the panel's tree shows the errand under the walk ("picking up on the way")
/// and the walk can be ended between two of its steps; <see cref="IInterjection.RunAsync"/> runs it to its end.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/MovementRoles.cs" region="IInterjectionSteps"/></example>
public interface IInterjectionSteps : IInterjection
{
    /// <summary>The errand, a mark before each of its steps.</summary>
    /// <param name="context">The walk it runs in.</param>
    Routine Run(InterjectionContext context);
}
