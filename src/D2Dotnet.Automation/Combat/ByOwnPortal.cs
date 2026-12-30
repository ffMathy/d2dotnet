namespace D2Dotnet.Automation.Combat;

/// <summary>The ground by their own standing town portal: where every step aside of a fight on foot ends when it can, so that the portal stays a way out.</summary>
// (Kept by the steps back from monsters only, not by those out of lightning and fire: a portal opened in the Chaos Sanctuary, seven steps aside in nine seconds, and at 50 %
// life it stood 31 off: the game left with some ten of the hall dead; run4502 08:10:22-08:10:32, 30 December 2026.)
internal static class ByOwnPortal
{
    /// <summary>How near the portal such a step ends: a step's length and a little.</summary>
    internal const int Near = 15;

    // From so far off their portal is a way out for one on foot.
    private const int ARunOff = 25;

    /// <summary>Whether a spot is by the portal at <paramref name="portal"/>; null when none stands within a run of <paramref name="at"/>.</summary>
    internal static Func<Point, bool>? Spots(Point? portal, Point at) =>
        portal is { } home && at.DistanceTo(home) <= ARunOff ? p => p.DistanceTo(home) <= Near : null;
}
