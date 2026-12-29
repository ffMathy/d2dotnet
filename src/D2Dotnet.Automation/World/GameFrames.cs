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

    /// <summary>
    /// The longest a player's action keeps the character from the next: one press of Inferno or Arctic Blast blows for 35 frames at least (Param1 in
    /// skills.txt), and its beginning and end take some more. The cap of a wait that ends as the game's own mode leaves the action.
    /// </summary>
    // (Given up on after 25 frames, the step's keys went into the blast that still blew and were lost, a Death Mauler's tentacles under them: five times in the
    // fights of run4410 07:26:44-07:28:55, 29 December 2026.)
    internal static TimeSpan LongestAction { get; } = Of(45);

    /// <summary><paramref name="frames"/> of the game's frames.</summary>
    public static TimeSpan Of(double frames) => TimeSpan.FromSeconds(frames / PerSecond);
}
