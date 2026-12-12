namespace D2Dotnet.Automation.World;

// Stage 69 of docs/architecture.md (step 9): the ILegacyCombat seam's Travelling, Retreating and CurrentWalk, which the
// SampleBot's Bot answered with the Traveler's flag, the Retreat's flag and the Walker's walk under way. Those are L3
// (Navigation, Survival), and the threats on the way (ThreatTracker) are L1, so it asks them through this role, the only
// way ThreatTracker knows about the walk; Navigation.WalkState implements it over the three.

/// <summary>What she is doing on her feet: travelling, retreating to town, and the walk under way.</summary>
public interface IWalkState
{
    /// <summary>True while she travels (the Traveler's flag): only what is worth its experience is fought.</summary>
    bool Travelling { get; }

    /// <summary>True while she retreats to town.</summary>
    bool Retreating { get; }

    /// <summary>Where the walk under way goes and its path, or null when she is not walking.</summary>
    (Point Target, IReadOnlyList<Point>? Path)? CurrentWalk { get; }
}
