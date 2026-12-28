using D2Dotnet.Game;

namespace D2Dotnet.Automation.Survival;

/// <summary>
/// The character's life as a share of all of it: what to compare two looks by. All of it changes under them (an Oak Sage dies or is cast
/// again, Battle Orders run out), and the game keeps the share: the points fall with it and nobody struck.
/// </summary>
// (Measured every 10 ms: 1069 of 1529 became 730 of 1034 as the Oak Sage died, 70 % before and after, and 730 of 1034 became 1119 of 1529
// as it was cast again; run4340 11:57:17 and 11:58:04, 28 December 2026.)
internal static class LifeShares
{
    /// <summary>The life left, as a share of all of it (1: all of it; the points themselves when all of it is not read).</summary>
    public static double LifeShare(this MainPlayer player) => (player.GetStat(StatId.Life) ?? 0) / (double)Math.Max(1, player.GetStat(StatId.MaxLife) ?? 1);
}
