namespace D2Dotnet.Automation.World;

/// <summary>
/// The game's own time: it runs 25 frames a second, a frame every 40 ms (.claude/rules/timings-from-the-game.md). A wait
/// the game gives no signal for (a click on a panel's tab, a dialog's row: nothing in memory says the tab changed) is a
/// number of its frames, not a guessed time; a wait that ends on a signal is looked at once a frame.
/// </summary>
public static class GameFrames
{
    /// <summary>The game's frames a second.</summary>
    public const int PerSecond = 25;

    /// <summary>One frame of the game: 40 ms.</summary>
    public static TimeSpan One { get; } = TimeSpan.FromSeconds(1.0 / PerSecond);

    /// <summary>
    /// The frames a click or key takes in a panel the game keeps no flag of (a stash or waypoint tab, a dialog's row, a
    /// shared page turned): it is read on the game's next frame and drawn on the one after, so the next click finds it.
    /// </summary>
    public static TimeSpan ClickTaken { get; } = Of(2);

    /// <summary><paramref name="frames"/> of the game's frames.</summary>
    public static TimeSpan Of(double frames) => TimeSpan.FromSeconds(frames / PerSecond);
}
