using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.World;
using D2Dotnet.Screen;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Windows;

// Moved verbatim from the SampleBot's Bot.Diagnostics.cs at stage 69 (step 3) of the architecture's migration, with their
// comments: Screenshot, Save (the capture and saving locks, the detached save chain, the overlay frame laid over the
// picture), ScreenshotFolder (FolderIn), ScreenshotBudget (DefaultBudget), KeepWithinBudget and FlushScreenshots
// (Flush). The capture is given to it (the game window's, GameScreen.Capture, in the bot), the overlay's frame is the
// IScreenshotLayer's (D2Dotnet.Overlay's OverlayImageStore), and the lines go through ILogger in the same words.

/// <summary>
/// Pictures of the game window (<see cref="GameScreen.Capture(nint)"/>), saved as JPEG with the overlay laid over them,
/// kept within <see cref="Budget"/> on disk.
/// </summary>
public sealed partial class GameScreenshots : IScreenshots, IDisposable
{
    /// <summary>The most the screenshots (trails and single ones) may take on disk: 1 GB, a rolling window.</summary>
    public const long DefaultBudget = 1L << 30;

    /// <summary>With this many pictures waiting for their file, one of no key moment (no line of its own) is left out.</summary>
    internal const int MostWaiting = 3;

    /// <summary>With this many waiting, every picture is left out, a key moment's too: each holds some 10 to 30 MB.</summary>
    internal const int MostWaitingKey = 12;

    private readonly Func<Screenshot> _capture;
    private readonly IScreenshotLayer? _layer;
    private readonly ILogger _logger;
    private readonly Lock _captureLock = new();
    private readonly Lock _savingLock = new();
    private Task _saving = Task.CompletedTask;
    private Task _capturing = Task.CompletedTask;
    private int _savedSinceCheck;
    private int _waiting;
    private readonly List<string> _asked = []; // (the files waiting for the next frame, under the saving lock)

    /// <summary>
    /// The picture already halved so many times, taken small by the graphics system (<see cref="GameScreen.Capture(nint, int)"/>)
    /// rather than taken whole and halved here: null, the whole one halved.
    /// </summary>
    public Func<int, Screenshot>? Shrunk { get; init; }

    /// <summary>Pictures of <paramref name="window"/> (<see cref="GameScreen.Capture(nint)"/>), saved in <paramref name="folder"/>.</summary>
    /// <param name="window">The game's window.</param>
    /// <param name="folder">Where they go (<see cref="FolderIn"/> of the bot's data folder).</param>
    /// <param name="layer">What is laid over each (the overlay's last frame), or null for nothing.</param>
    /// <param name="logger">Where each one is, and why one was not saved; null for nowhere.</param>
    public static GameScreenshots Of(GameWindow window, string folder, IScreenshotLayer? layer, ILogger<GameScreenshots>? logger)
    {
        ArgumentNullException.ThrowIfNull(window);
        return new GameScreenshots(() => GameScreen.Capture(window.Handle), folder, layer, logger) { Shrunk = halvings => GameScreen.Capture(window.Handle, halvings) };
    }

    /// <summary>Pictures taken by <paramref name="capture"/>, saved in <paramref name="folder"/>.</summary>
    /// <param name="capture">Takes the picture (it may throw an <see cref="IOException"/>, an <see cref="InvalidOperationException"/> or a <see cref="System.ComponentModel.Win32Exception"/>).</param>
    /// <param name="folder">Where they go.</param>
    /// <param name="layer">What is laid over each (the overlay's last frame), or null for nothing.</param>
    /// <param name="logger">Where each one is, and why one was not saved.</param>
    public GameScreenshots(Func<Screenshot> capture, string folder, IScreenshotLayer? layer = null, ILogger<GameScreenshots>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(capture);
        ArgumentException.ThrowIfNullOrEmpty(folder);
        (_capture, Folder, _layer) = (capture, folder, layer);
        _logger = (ILogger?)logger ?? NullLogger.Instance;
    }

    /// <summary>The screenshots' folder in the bot's data folder: its <c>screenshots</c> folder.</summary>
    /// <param name="dataFolder">The bot's data folder (%LOCALAPPDATA%\D2Dotnet, or D2DOTNET_DATA).</param>
    public static string FolderIn(string dataFolder) => Path.Combine(dataFolder, "screenshots");

    /// <inheritdoc />
    public string Folder { get; }

    /// <summary>The most the screenshots may take on disk (<see cref="DefaultBudget"/> unless set).</summary>
    public long Budget { get; init; } = DefaultBudget;

    /// <summary>
    /// Saves a picture of the game window to %LOCALAPPDATA%\D2Dotnet\screenshots, named after the time and
    /// <paramref name="reason"/>, and logs where; for seeing afterwards what went wrong. Returns the path, or null when
    /// the picture could not be taken.
    /// </summary>
    /// <param name="reason">Why, in a few words.</param>
    public string? Screenshot(string reason) => Save(Folder, $"{DateTime.Now:yyyyMMdd-HHmmss}", reason, log: true, wait: true);

    /// <summary>
    /// A picture of the game window now, halved <paramref name="halvings"/> times, with the overlay laid over it, taken under
    /// the same lock as the saved ones.
    /// </summary>
    /// <param name="halvings">How many times the picture is halved before the overlay is laid over it (a small picture costs far
    /// less to lay the overlay over: a 4500 by 3000 window took some 470 ms a frame laid over whole, then halved twice).</param>
    /// <exception cref="IOException">The picture could not be taken (also <see cref="InvalidOperationException"/>, <see cref="System.ComponentModel.Win32Exception"/>).</exception>
    public Screenshot Capture(int halvings = 0)
    {
        var shrunk = halvings > 0 ? Shrunk : null;
        var shot = Locked(() => shrunk is not null ? shrunk(halvings) : _capture(), halvings);
        if (shrunk is null)
            for (var i = 0; i < halvings; i++)
                shot = shot.Half();
        return _layer?.Layer is { } frame ? shot.WithLayer(frame.Width, frame.Height, frame.Pixels) : shot;
    }

    // One capture under the lock every picture shares, and where a slow one's time went: one held the bot 7.4 s in
    // Tristram, run3659 20:53:27-34, 19 December 2026, with the recording taking a frame a second under the same lock.
    private Screenshot Locked(Func<Screenshot> take, int halvings)
    {
        var asked = System.Diagnostics.Stopwatch.StartNew();
        TimeSpan waited;
        Screenshot shot;
        lock (_captureLock)
        {
            waited = asked.Elapsed;
            shot = take();
        }

        if (asked.Elapsed > SlowCapture)
            Log(_logger, $"Slow picture on {Thread.CurrentThread.Name ?? "a pool thread"}: {asked.Elapsed.TotalMilliseconds:F0} ms, {waited.TotalMilliseconds:F0} of them waiting for the capture's lock, halved {halvings} times.");
        return shot;
    }

    // A picture slower than this is logged with where its time went.
    private static readonly TimeSpan SlowCapture = TimeSpan.FromSeconds(1);

    /// <summary>The provider that made it disposed, however the run ended: <see cref="Flush"/>.</summary>
    // (--screenshot exited with the JPEG still being written on the pool, its path logged and 0 returned.)
    public void Dispose() => Flush();

    /// <summary>Waits (up to 10 seconds) until the screenshots taken so far are on disk: before the bot exits.</summary>
    public void Flush()
    {
        Task capturing, saving;
        lock (_savingLock)
            capturing = _capturing;
        capturing.Wait(TimeSpan.FromSeconds(10)); // (each queues its file before it ends)
        lock (_savingLock)
            saving = _saving;
        saving.Wait(TimeSpan.FromSeconds(10));
    }

    /// <summary>
    /// Deletes the oldest screenshots until all of them take at most <see cref="Budget"/>, and the trail
    /// folders left empty (a picture every 3 seconds as PNG once filled a 1 TB disk).
    /// </summary>
    public void KeepWithinBudget()
    {
        try
        {
            if (!Directory.Exists(Folder))
                return;
            var files = new DirectoryInfo(Folder).EnumerateFiles("*", SearchOption.AllDirectories)
                .OrderByDescending(f => f.LastWriteTimeUtc).ToList();
            long kept = 0;
            foreach (var file in files)
            {
                if (kept + file.Length <= Budget)
                {
                    kept += file.Length;
                    continue;
                }

                try
                {
                    file.Delete();
                }
                catch (IOException)
                {
                }
            }

            var trails = Path.Combine(Folder, "trail");
            if (Directory.Exists(trails))
            {
                foreach (var empty in new DirectoryInfo(trails).GetDirectories().Where(d => !d.EnumerateFileSystemInfos().Any()))
                    empty.Delete();
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log(_logger, $"Could not keep the screenshots within their budget: {e.Message}");
        }
    }

    /// <inheritdoc />
    // (The capture waits for the window's next frame, some 250 ms: taken on the caller's time at the start and the end of
    // every fight with a boss, a unique or a summoner, and of each of the thirty flies round Hephasto, the character stood that long
    // among them each time: "the loop 253" in 300 such fights, 7 in the others.)
    public string? Save(string folder, string prefix, string reason, bool log) => Save(folder, prefix, reason, log, wait: false);

    private string? Save(string folder, string prefix, string reason, bool log, bool wait)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(prefix);
        ArgumentNullException.ThrowIfNull(reason);
        // (No limit to the queue: on a machine busy building, the files fell three minutes behind and the pictures waiting
        // for theirs took 9 GB of memory.)
        if (!wait && Volatile.Read(ref _waiting) >= (log ? MostWaitingKey : MostWaiting))
        {
            if (log)
                Log(_logger, $"No screenshot of \"{reason}\": {MostWaitingKey} are still waiting to be saved.");
            return null;
        }

        try
        {
            Directory.CreateDirectory(folder);
            var name = string.Concat(reason.Select(c => char.IsLetterOrDigit(c) ? c : '-')).Trim('-');
            var path = Path.Combine(folder, name.Length == 0 ? $"{prefix}.jpg" : $"{prefix}-{name[..Math.Min(name.Length, 60)]}.jpg");
            Interlocked.Increment(ref _waiting);
            if (wait)
                CaptureThenSave(() => [path]);
            else
            {
                // (One frame for all that wait for one: each took its own, half a second to a second on a busy machine, and "at the Malus" showed the loading screen of
                // three seconds later, behind five of a fight; run4564 02:55:10, 31 December 2026.)
                lock (_savingLock)
                {
                    _asked.Add(path);
                    if (_asked.Count == 1)
                        _capturing = DetachedStart.Run(() => _capturing.ContinueWith(_ =>
                    {
                        try
                        {
                            CaptureThenSave(TakeAsked);
                        }
                        catch (Exception e) when (e is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
                        {
                            Log(_logger, $"No screenshot: {e.Message}");
                        }
                    }, TaskScheduler.Default));
                }
            }

            if (log)
                Log(_logger, $"Screenshot: {path}");
            return path;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            Log(_logger, $"No screenshot: {e.Message}");
            return null;
        }
    }

    private List<string> TakeAsked()
    {
        lock (_savingLock)
        {
            List<string> asked = [.. _asked];
            _asked.Clear();
            return asked;
        }
    }

    // The picture taken now, for every file asked for by then; the JPEG, the files and the budget's scan of the folder (1 to 2 seconds
    // together) after those queued before it.
    private void CaptureThenSave(Func<List<string>> asked)
    {
        Screenshot? taken = null;
        List<string> paths = [];
        try
        {
            taken = Locked(() =>
            {
                paths = asked();
                return _capture();
            }, 0);
        }
        finally
        {
            if (taken is null)
                Interlocked.Add(ref _waiting, -paths.Count);
        }

        var shot = taken;
        // The overlay as it is now, not when the file is written: with the pictures queueing behind each other (5 to
        // 30 s on a busy machine), one of them dead read "Life 100%" and "Fighting Sand Raer".
        var layer = _layer?.Layer;
        lock (_savingLock)
        {
            // (Off the flow, stage 60: its callbacks never take the bot's safe point.)
            _saving = DetachedStart.Run(() => _saving.ContinueWith(_ =>
            {
                try
                {
                    // The overlay drawn over it (the capture is of the game window alone).
                    if (layer is { } frame)
                        shot = shot.WithLayer(frame.Width, frame.Height, frame.Pixels);
                    shot.SaveJpeg(paths[0], quality: 80);
                    foreach (var other in paths.Skip(1))
                        File.Copy(paths[0], other, overwrite: true);
                    if (Interlocked.Increment(ref _savedSinceCheck) % 20 == 0)
                        KeepWithinBudget();
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    Log(_logger, $"No screenshot saved at {paths[0]}: {e.Message}");
                }
                finally
                {
                    Interlocked.Add(ref _waiting, -paths.Count);
                }
            }, TaskScheduler.Default));
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
