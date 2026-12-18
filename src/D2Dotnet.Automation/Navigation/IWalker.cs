using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Game;
using D2Dotnet.Maps;

namespace D2Dotnet.Automation.Navigation;

// Stage 69 (step 15) of the architecture's migration: the Walker's walk, as the quests ask it (with the fight on the way). A role of its own so the quests' tests fake it (convention (d), as
// IRoomMaker and ICarriedItems at steps 13 and 14): the quests took it from the SampleBot's bot through ILegacyQuestSteps.

/// <summary>The walk to a spot, a few subtiles at a time, fighting on the way when asked.</summary>
/// <remarks>
/// Default <see cref="Walker"/>, with its <see cref="IInterjection"/>s at each step and its
/// <see cref="IStuckHandler"/>s at a stall. One of your own, registered before <c>AddD2Automation</c>, reaches what
/// asks for the interface; the services that use more of the class keep the library's, unless that class is
/// registered too.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/MovementRoles.cs" region="IWalker"/></example>
public interface IWalker
{
    /// <summary>Walks along a path to <paramref name="target"/>, fighting on the way when asked.</summary>
    /// <param name="grid">The level's walkable grid.</param>
    /// <param name="target">Where to.</param>
    /// <param name="arriveWithin">How near counts as there.</param>
    /// <param name="fight">Whether to fight on the way (and run the chores); false on a retreat.</param>
    /// <param name="until">Ends the walk early when it holds.</param>
    /// <param name="what">What is there, by name, for the panel (else what stands at the spot).</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    Task WalkToAsync(MapGrid grid, Point target, int arriveWithin, bool fight, Func<bool>? until = null, string? what = null,
        CancellationToken cancellationToken = default);
}

/// <summary>An <see cref="IWalker"/> whose walk is a routine: a mark at the head of each of its rounds (.claude/rules/flow-and-interrupts.md).</summary>
/// <remarks>
/// <see cref="IWalker"/> shipped, so the walk as a routine is this interface's (the <see cref="Walker"/> is one). What
/// walks as part of something bigger nests <see cref="Walk"/> through <see cref="Walks.To"/>, so its marks are the
/// bigger thing's: the panel's tree shows the walk and its errands under it, and it can be ended between two rounds.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/MovementRoles.cs" region="IWalkerSteps"/></example>
public interface IWalkerSteps : IWalker
{
    /// <summary>The walk to <paramref name="target"/> as a routine, ended at the first mark at which <paramref name="until"/> holds.</summary>
    /// <param name="grid">The level's walkable grid.</param>
    /// <param name="target">Where to.</param>
    /// <param name="arriveWithin">How near counts as there.</param>
    /// <param name="fight">Whether to fight on the way (and run the chores); false on a retreat.</param>
    /// <param name="until">Ends the walk early when it holds.</param>
    /// <param name="what">What is there, by name, for the panel (else what stands at the spot).</param>
    Routine Walk(MapGrid grid, Point target, int arriveWithin, bool fight, Func<bool>? until = null, string? what = null);
}

/// <summary>Walks as routines, of any <see cref="IWalker"/>.</summary>
public static class Walks
{
    /// <summary>
    /// The walk of <paramref name="walker"/> as a routine: its own when it is an <see cref="IWalkerSteps"/>, else one step
    /// that runs <see cref="IWalker.WalkToAsync"/> to its end.
    /// </summary>
    /// <param name="walker">Who walks.</param>
    /// <param name="grid">The level's walkable grid.</param>
    /// <param name="target">Where to.</param>
    /// <param name="arriveWithin">How near counts as there.</param>
    /// <param name="fight">Whether to fight on the way.</param>
    /// <param name="until">Ends the walk early when it holds.</param>
    /// <param name="what">What is there, by name, for the panel.</param>
    public static Routine To(IWalker walker, MapGrid grid, Point target, int arriveWithin, bool fight, Func<bool>? until = null, string? what = null)
    {
        ArgumentNullException.ThrowIfNull(walker);
        return walker is IWalkerSteps steps
            ? steps.Walk(grid, target, arriveWithin, fight, until, what)
            : Routines.Do("", cancellationToken => walker.WalkToAsync(grid, target, arriveWithin, fight, until, what, cancellationToken));
    }
}
