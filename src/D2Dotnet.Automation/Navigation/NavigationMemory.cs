namespace D2Dotnet.Automation.Navigation;

// Stage 32 of docs/architecture.md (section 8.3): the ways that failed her, which the travel and the waypoints keep so
// as not to take them again: the SampleBot's Bot._failedSeams (Bot.Travel.cs), _stuckWarps and _failedWaypoints
// (Bot.Waypoints.cs), moved as they were. They are kept for the run, as the bot's fields were (the seams and warps by
// the act's seed, so a new game's map does not inherit them); scoping them to a game is its own behaviour: commit. (The
// ways into a level that would not take her are the WarpTraveler's since stage 31.)

/// <summary>The crossings and waypoints that failed her, not taken again.</summary>
public sealed class NavigationMemory
{
    /// <summary>Seams (by act seed, from and to) that found no way through on foot.</summary>
    public HashSet<(uint Seed, AreaId From, AreaId To)> FailedSeams { get; } = [];

    /// <summary>Warps that could not be entered (the map's seed, from, to): no waypoint that leads straight back to one.</summary>
    public HashSet<(uint Seed, AreaId From, AreaId To)> StuckWarps { get; } = [];

    /// <summary>Waypoints that did not take her (not activated after all): not tried again.</summary>
    public HashSet<AreaId> FailedWaypoints { get; } = [];

    /// <summary>The seams of the act of <paramref name="seed"/> that found no way through, as the route search avoids them.</summary>
    public HashSet<(AreaId From, AreaId To)> FailedSeamsOf(uint seed) =>
        FailedSeams.Where(f => f.Seed == seed).Select(f => (f.From, f.To)).ToHashSet();
}
