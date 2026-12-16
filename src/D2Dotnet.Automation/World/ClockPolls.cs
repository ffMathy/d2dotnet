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

    /// <summary>
    /// <see cref="PollAsync"/> for the synchronous code (the panels' closer, the quest log's picture): until
    /// <paramref name="done"/>, looked at once a frame of the game, at most <paramref name="limit"/>; true when it came.
    /// </summary>
    public static bool Poll(this IGameClock clock, Func<bool> done, TimeSpan limit, string why, CancellationToken cancellationToken = default)
    {
        var start = clock.Time.GetTimestamp();
        while (!done())
        {
            if (clock.Time.GetElapsedTime(start) >= limit)
                return false;
            clock.Sleep(GameFrames.One, why, cancellationToken);
        }

        return true;
    }
}
