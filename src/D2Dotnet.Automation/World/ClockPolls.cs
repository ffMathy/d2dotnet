namespace D2Dotnet.Automation.World;

/// <summary>Waits for something the game shows, looked at often, with a limit (in place of a fixed sleep long enough for a slow game).</summary>
internal static class ClockPolls
{
    /// <summary>How often the game is looked at.</summary>
    private static readonly TimeSpan Every = TimeSpan.FromMilliseconds(25);

    /// <summary>Waits until <paramref name="done"/>, at most <paramref name="limit"/>; true when it came.</summary>
    public static async Task<bool> PollAsync(this IGameClock clock, Func<bool> done, TimeSpan limit, string why, CancellationToken cancellationToken = default)
    {
        var start = clock.Time.GetTimestamp();
        while (!done())
        {
            if (clock.Time.GetElapsedTime(start) >= limit)
                return false;
            await clock.DelayAsync(Every, why, cancellationToken).ConfigureAwait(false);
        }

        return true;
    }
}
