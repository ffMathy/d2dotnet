namespace D2Dotnet.Automation.Session;

// Stage 26 of the architecture's migration (.claude/rules/state-lifetimes.md): the SampleBot's Bot._newGameForRoute. Kept once per process, as it was
// (never reset); making it per game would be its own behaviour: commit.

/// <summary>
/// The one new game a process may start for want of a route (no way on foot, no portal, no waypoint: a new game starts
/// in town). Once per process, never given back.
/// </summary>
public sealed class NewGameFallbackBudget
{
    private int _used;

    /// <summary>True once the new game has been taken.</summary>
    public bool Used => Volatile.Read(ref _used) != 0;

    /// <summary>Takes the new game: true the first time, false ever after.</summary>
    public bool TryTake() => Interlocked.Exchange(ref _used, 1) == 0;
}
