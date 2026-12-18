using D2Dotnet.Automation.World;

namespace D2Dotnet.Automation.Town;

// Stage 38 of the architecture's migration: the town's Wait (TownChores.Wait and StashPanel.Wait, the same loop), on the game's
// clock: the condition asked every 30 ms until it holds or the time is up, then once more. (Stage 63: awaited, WaitAsync.)
internal static class TownWaits
{
    public static async Task<bool> WaitAsync(IGameClock clock, Func<bool> condition, double seconds, string why, CancellationToken cancellationToken)
    {
        var deadline = clock.Time.GetUtcNow().AddSeconds(seconds);
        while (clock.Time.GetUtcNow() < deadline)
        {
            if (condition())
                return true;
            await clock.DelayAsync(TimeSpan.FromMilliseconds(30), why, cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        return condition();
    }
}
