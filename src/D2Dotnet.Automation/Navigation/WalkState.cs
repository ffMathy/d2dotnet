using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.World;

namespace D2Dotnet.Automation.Navigation;

// Stage 69 of the architecture's migration (step 9): the ILegacyCombat seam's Travelling, Retreating and CurrentWalk as the
// SampleBot's Bot answered them (Traveler.Travelling, Bot.Retreating = the Retreat's flag, and Walker.Current's target and
// path), for the L1 threats on the way (World.ThreatTracker) and the clear of an area. Each is taken through Lazy: the
// traveller, the retreat and the walker take the monster reads and the threats this serves (convention (c)).

/// <summary>The <see cref="IWalkState"/> over the <see cref="Traveler"/>, the <see cref="Retreat"/> and the <see cref="Walker"/>.</summary>
public sealed class WalkState : IWalkState
{
    private readonly Lazy<Traveler> _traveler;
    private readonly Lazy<Retreat> _retreat;
    private readonly Lazy<Walker> _walker;

    /// <summary>Their travel, retreat and walk, read from <paramref name="traveler"/>, <paramref name="retreat"/> and <paramref name="walker"/>.</summary>
    /// <param name="traveler">The travel between areas (its Travelling flag).</param>
    /// <param name="retreat">The retreat to town (its Retreating flag).</param>
    /// <param name="walker">The walk under way.</param>
    public WalkState(Lazy<Traveler> traveler, Lazy<Retreat> retreat, Lazy<Walker> walker)
    {
        ArgumentNullException.ThrowIfNull(traveler);
        ArgumentNullException.ThrowIfNull(retreat);
        ArgumentNullException.ThrowIfNull(walker);
        (_traveler, _retreat, _walker) = (traveler, retreat, walker);
    }

    /// <inheritdoc/>
    public bool Travelling => _traveler.Value.Travelling;

    /// <inheritdoc/>
    public bool Retreating => _retreat.Value.Retreating;

    /// <inheritdoc/>
    public (Point Target, IReadOnlyList<Point>? Path)? CurrentWalk =>
        _walker.Value.Current is { } walk ? (walk.Target, walk.Path) : null;
}
