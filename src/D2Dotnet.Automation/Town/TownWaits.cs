using D2Dotnet.Automation.World;

namespace D2Dotnet.Automation.Town;

// Stage 38 of docs/architecture.md: the town's Wait (TownChores.Wait and StashPanel.Wait, the same loop), on the game's
// clock: the condition asked every 100 ms until it holds or the time is up, then once more.
internal static class TownWaits
{
    public static bool Wait(IGameClock clock, Func<bool> condition, double seconds, string why)
    {
        var deadline = clock.Time.GetUtcNow().AddSeconds(seconds);
        while (clock.Time.GetUtcNow() < deadline)
        {
            if (condition())
                return true;
            clock.Sleep(TimeSpan.FromMilliseconds(100), why);
        }

        return condition();
    }
}
