using D2Dotnet.Game;

namespace D2Dotnet.Automation.World;

// An object clicked to open (a door, a trap door, the stairs a lever opens) goes from its idle mode (0) through operating
// (1) to opened (2): the wait after the click ends when it is open, read from the game, not after a fixed time
// (.claude/rules/timings-from-the-game.md). Before, 500 ms after each door or cover and 1.5 s after the sewers' lever.
internal static class ObjectWaits
{
    /// <summary>The object's mode for opened.</summary>
    public const uint Opened = 2;

    /// <summary>
    /// Until each of <paramref name="objects"/> that <paramref name="matches"/> is opened (or none is left in sight); false when
    /// <paramref name="cap"/> passed first.
    /// </summary>
    public static async Task<bool> OpenedAsync(this IGameClock clock, Func<IEnumerable<GameObject>> objects, Func<GameObject, bool> matches, TimeSpan cap,
        string why, CancellationToken cancellationToken) =>
        await clock.UntilAsync(() => objects().Where(matches).All(o => o.Mode >= Opened), cap, why, cancellationToken)
            .ConfigureAwait(false);
}
