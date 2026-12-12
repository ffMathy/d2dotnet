using D2Dotnet.Game;
using D2Dotnet.Maps;

namespace D2Dotnet.Automation.Navigation;

// Stage 69 (step 15) of docs/architecture.md: the Walker's walk, as the quests ask it (with the fight on the way). A role of its own so the quests' tests fake it (convention (d), as
// IRoomMaker and ICarriedItems at steps 13 and 14): the quests took it from the SampleBot's bot through ILegacyQuestSteps.

/// <summary>The walk to a spot, a few subtiles at a time, fighting on the way when asked.</summary>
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
