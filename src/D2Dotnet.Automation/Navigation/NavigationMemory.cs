namespace D2Dotnet.Automation.Navigation;

// Stage 32 of the architecture's migration (.claude/rules/state-lifetimes.md): the ways that failed them, which the travel and the waypoints keep so
// as not to take them again: the SampleBot's Bot._failedSeams (Bot.Travel.cs), _stuckWarps and _failedWaypoints
// (Bot.Waypoints.cs), moved as they were. The seams and warps are kept for the run by the
// act's seed, so a new game's map does not inherit them; the waypoints for the game (one that failed in Normal was left out
// in Nightmare too, once activated there). (The
// ways into a level that would not take them are the WarpTraveler's since stage 31.)

/// <summary>The crossings and waypoints that failed them, not taken again.</summary>
public sealed class NavigationMemory
{
    /// <summary>Seams (by act seed, from and to) that found no way through on foot.</summary>
    public HashSet<(uint Seed, AreaId From, AreaId To)> FailedSeams { get; } = [];

    /// <summary>Warps that could not be entered (the map's seed, from, to): no waypoint that leads straight back to one.</summary>
    public HashSet<(uint Seed, AreaId From, AreaId To)> StuckWarps { get; } = [];

    /// <summary>
    /// How often a failed seam was walked again as the only way left (by act seed, from and to): at most
    /// <see cref="OnlyWayRetryLimit"/> times. (Run3759 02:27-02:29: to and fro at the River of Flame's edge marked the one seam
    /// into the Chaos Sanctuary failed; with no route left, every waypoint back to the river sent them home by portal, twenty
    /// times, until the travel's step limit stopped the bot.)
    /// </summary>
    public Dictionary<(uint Seed, AreaId From, AreaId To), int> OnlyWayRetries { get; } = [];

    /// <summary>How often a failed seam that is the only way is walked again.</summary>
    public const int OnlyWayRetryLimit = 3;

    /// <summary>Waypoints that did not take them (not activated after all): not tried again in this game, unless activated.</summary>
    public HashSet<AreaId> FailedWaypoints { get; } = [];

    /// <summary>
    /// The levels whose monsters the character killed all of in this game (every room looked through, all fought): no levelling in
    /// them until a new game brings them back. (Sereth, a new Amazon, cleared the Den of Evil for its quest and was sent
    /// to level in it at once, 27 empty rooms walked, run3728 19:22, 20 December 2026.)
    /// </summary>
    public HashSet<AreaId> ClearedLevels { get; } = [];

    /// <summary>A new game: its waypoints are tried again (on another difficulty they are others), its levels' monsters are back, and the only way somewhere is worth its tries anew.</summary>
    public void ForgetGame()
    {
        FailedWaypoints.Clear();
        ClearedLevels.Clear();
        OnlyWayRetries.Clear();
    }

    /// <summary>The seams of the act of <paramref name="seed"/> that found no way through, as the route search avoids them.</summary>
    public HashSet<(AreaId From, AreaId To)> FailedSeamsOf(uint seed) =>
        FailedSeams.Where(f => f.Seed == seed).Select(f => (f.From, f.To)).ToHashSet();
}
