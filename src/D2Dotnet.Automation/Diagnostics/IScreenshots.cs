namespace D2Dotnet.Automation.Diagnostics;

// Stage 69 (step 3) of the architecture's migration: what the SampleBot's Bot.Diagnostics did with the game's picture
// (Screenshot, Save, ScreenshotFolder, KeepWithinBudget, FlushScreenshots), behind an interface so the cross-cutting
// diagnostics (the proof trail, the quest log's picture) use it without the Windows capture: D2Dotnet.Automation.Windows'
// GameScreenshots implements it.

/// <summary>
/// Pictures of the game window, saved as JPEG with the overlay laid over them (<see cref="IScreenshotLayer"/>), kept
/// within a budget on disk: for seeing afterwards what happened.
/// </summary>
/// <remarks>
/// The default is D2Dotnet.Automation.Windows' <c>GameScreenshots</c>, registered with the attached game
/// (<c>AddAttachedGame</c>).
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/SessionRoles.cs" region="IScreenshots"/></example>
public interface IScreenshots
{
    /// <summary>The folder the screenshots go in (the trails in its <c>trail</c> folder).</summary>
    string Folder { get; }

    /// <summary>
    /// Saves a picture of the game window in <see cref="Folder"/>, named after the time and <paramref name="reason"/>, and
    /// logs where. Returns the path, or null when the picture could not be taken.
    /// </summary>
    /// <param name="reason">Why, in a few words (the file's name ends with it).</param>
    string? Screenshot(string reason);

    /// <summary>
    /// Saves a picture of the game window in <paramref name="folder"/>, named <c>prefix-reason.jpg</c>, without holding the
    /// caller up: it is taken and written in the background, at once unless one is being taken. Returns the path it goes
    /// to, or null when the folder cannot be made (a picture that cannot be taken is logged).
    /// </summary>
    /// <param name="folder">Where.</param>
    /// <param name="prefix">The start of its name (a time, a number).</param>
    /// <param name="reason">Why, in a few words (empty for none).</param>
    /// <param name="log">Whether its path is logged.</param>
    string? Save(string folder, string prefix, string reason, bool log);

    /// <summary>Deletes the oldest screenshots until all of them fit the budget, and the trail folders left empty.</summary>
    void KeepWithinBudget();

    /// <summary>Waits (up to 10 seconds) until the screenshots taken so far are on disk: before the bot exits.</summary>
    void Flush();
}

/// <summary>Pictures taken without holding the caller up.</summary>
public static class ScreenshotsExtensions
{
    /// <summary>
    /// Saves a picture of the game window in <see cref="IScreenshots.Folder"/>, named after the time and
    /// <paramref name="reason"/>, taken and written in the background, and logs where: for the bot's own flow, which
    /// <see cref="IScreenshots.Screenshot"/> holds up for the capture. Returns the path it goes to, or null.
    /// </summary>
    /// <param name="screenshots">The screenshots.</param>
    /// <param name="reason">Why, in a few words (the file's name ends with it).</param>
    // (The capture shares its lock with the recording of the last seconds, which takes it again at once every quarter second:
    // a fight's "gave up on" picture held the flow 7.3 s with no heartbeat among Carvers in Tristram, run3659 20:53:34,
    // 19 December 2026; 0.6 to 0.8 s gaps every fight with Blood Raven before it.)
    public static string? ScreenshotLater(this IScreenshots screenshots, string reason)
    {
        ArgumentNullException.ThrowIfNull(screenshots);
        return screenshots.Save(screenshots.Folder, $"{DateTime.Now:yyyyMMdd-HHmmss}", reason, log: true);
    }
}

/// <summary>
/// What is laid over a screenshot: the game's own capture leaves the overlay out (stage 69: D2Dotnet.Overlay's
/// OverlayImageStore implements it with the overlay's last frame).
/// </summary>
/// <remarks>
/// No default: without one a picture is the game alone. The overlay (D2Dotnet.Overlay) registers its own.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/SessionRoles.cs" region="IScreenshotLayer"/></example>
public interface IScreenshotLayer
{
    /// <summary>The layer now, or null when there is none.</summary>
    ScreenshotLayer? Layer { get; }
}

/// <summary>A picture laid over a screenshot: premultiplied BGRA pixels, its own size.</summary>
/// <param name="Width">Its width, in pixels.</param>
/// <param name="Height">Its height, in pixels.</param>
/// <param name="Pixels">Its pixels, row by row, four bytes each (premultiplied blue, green, red, alpha).</param>
#pragma warning disable CA1819 // (A frame's pixels, handed whole to Screenshot.WithLayer.)
public sealed record ScreenshotLayer(int Width, int Height, byte[] Pixels);
#pragma warning restore CA1819
