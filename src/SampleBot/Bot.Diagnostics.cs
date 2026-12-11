using D2Dotnet;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;
using D2Dotnet.Screen;

internal sealed partial class Bot
{
    /// <summary>Logs a failure with a screenshot of it (in the trail when one runs), so it can be seen what went wrong.</summary>
    public void Failure(string message)
    {
        Log(message);
        if (TrailFolder is null)
            Screenshot(message);
        else
            Proof(message);
    }

    /// <summary>Times a part of the bot's work; logs it when it took over 100 ms (where the character idles).</summary>
    private readonly struct Timed(string what) : IDisposable
    {
        private readonly long _start = System.Diagnostics.Stopwatch.GetTimestamp();

        public void Dispose()
        {
            var ms = System.Diagnostics.Stopwatch.GetElapsedTime(_start).TotalMilliseconds;
            if (ms > 100)
                Log($"Slow: {what} took {ms:F0} ms.");
        }
    }

    // A teleport, its time added up: the cast (one that moved her), the casts that did not, and the gap since the last
    // one ended (what the walk did between the hops).
    // The time from arriving in an area to her first move there (a walk step or a teleport), logged once an area.
    private void NoteFirstMove(AreaId area, string how)
    {
        if (Heart.Arrival.ArrivedAt is not { } arrived)
            return;
        Log($"Moving ({how}) {(DateTime.UtcNow - arrived).TotalSeconds:F1} s after arriving in {area}.");
        Heart.Arrival.ArrivedAt = null;
    }

    public static void Log(string message)
    {
        // (Stage 14: the time of the line is the reporter's, the overlay takes the line from the event bus.)
        BotDiagnostics.Reporter.Logged();
        BotDiagnostics.Events.Publish(new D2Dotnet.Automation.Diagnostics.LogWritten(message));
        Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] {message}");
    }

    // (A forwarder to the reporter from stage 14 until stage 69, as the members below. Stage 65: _lastLog went with the
    // watchdog, which reads the reporter's LastLogAt.)

    /// <summary>What the bot is doing now, for the watchdog (see <see cref="Watchdog"/>).</summary>
    public static string Step
    {
        get => BotDiagnostics.Reporter.Step;
        set => BotDiagnostics.Reporter.Step = value;
    }

    /// <summary>Why she does what she does now: the innermost reason, and the outermost (the quest) when it is another.</summary>
    public static string Why => BotDiagnostics.Reporter.Why;

    /// <summary>A reason for what follows, until the returned scope is disposed (see <see cref="Why"/>).</summary>
    public static IDisposable Because(string why) => BotDiagnostics.Reporter.Because(why);

    /// <summary>Inputs sent to the game so far, and when the last went (for the idle log: busy, or ignored).</summary>
    public static int InputCount => BotDiagnostics.Inputs.Count;
    public static DateTime LastInputAt => BotDiagnostics.Inputs.LastAt;

    // (Stage 65: StartWatchdog, StartHeartbeatGapLog, StartHangProbe and StartIdleLog moved verbatim to the hosted
    // services of BotHostedServices.cs, Watchdog, HangProbe and IdleMonitor, started by the GoalHost with the bot.)

    /// <summary>Where in the walk or the potion checks the bot is (for the hang probe: the step alone did not say).</summary>
    public static string Where
    {
        get => BotDiagnostics.Reporter.Where;
        set => BotDiagnostics.Reporter.Where = value;
    }

    /// <summary>
    /// Saves a picture of the game window to %LOCALAPPDATA%\D2Dotnet\screenshots, named after the time and
    /// <paramref name="reason"/>, and logs where; for seeing afterwards what went wrong. Returns the path, or null when
    /// the picture could not be taken.
    /// </summary>
    public string? Screenshot(string reason) => Save(ScreenshotFolder, $"{DateTime.Now:yyyyMMdd-HHmmss}", reason, log: true);

    internal static readonly string ScreenshotFolder =
        Path.Combine(BotFiles.Folder, "screenshots");

    // ---- The screenshot trail ----

    /// <summary>The folder of this run's screenshot trail, or null when there is none (see <see cref="StartTrail"/>).</summary>
    public string? TrailFolder => Heart.Trail.Folder;

    /// <summary>
    /// Starts a trail of screenshots for this run, as proof of what happened: one every <paramref name="seconds"/>, and
    /// one at each moment <see cref="Proof"/> is called (see <see cref="ProofTrail.Start"/>).
    /// </summary>
    public void StartTrail(int seconds) => Heart.Trail.Start(seconds);

    /// <summary>
    /// A screenshot in the trail, named after the moment (nothing when no trail is running): published as a
    /// <see cref="D2Dotnet.Automation.Diagnostics.KeyMoment"/> on the bot's events, which the <see cref="ProofTrail"/> takes.
    /// </summary>
    public void Proof(string moment, bool log = true) =>
        Heart.Events.Publish(new D2Dotnet.Automation.Diagnostics.KeyMoment(moment, log));

    /// <summary>Opens the quest log, pictures it in the trail (or as a plain screenshot without one), and closes it: proof of a quest's state.</summary>
    public void ProofQuestLog(string moment)
    {
        ClosePanels();
        Press(Keys.QuestLog);
        Clock.Sleep(TimeSpan.FromMilliseconds(700), "ProofQuestLog");
        if (TrailFolder is null)
            Screenshot(moment);
        else
            Proof(moment);
        ClosePanels();
    }

    private readonly object _captureLock = new();
    private readonly object _savingLock = new();
    private Task _saving = Task.CompletedTask;

    /// <summary>Waits (up to 10 seconds) until the screenshots taken so far are on disk: before the bot exits.</summary>
    public void FlushScreenshots()
    {
        Task saving;
        lock (_savingLock)
            saving = _saving;
        saving.Wait(TimeSpan.FromSeconds(10));
    }
    private int _savedSinceCheck;

    /// <summary>The most the screenshots (trails and single ones) may take on disk: 1 GB, a rolling window.</summary>
    public const long ScreenshotBudget = 1L << 30;

    /// <summary>
    /// Deletes the oldest screenshots until all of them take at most <see cref="ScreenshotBudget"/>, and the trail
    /// folders left empty (a picture every 3 seconds as PNG once filled a 1 TB disk).
    /// </summary>
    public static void KeepWithinBudget()
    {
        try
        {
            if (!Directory.Exists(ScreenshotFolder))
                return;
            var files = new DirectoryInfo(ScreenshotFolder).EnumerateFiles("*", SearchOption.AllDirectories)
                .OrderByDescending(f => f.LastWriteTimeUtc).ToList();
            long kept = 0;
            foreach (var file in files)
            {
                if (kept + file.Length <= ScreenshotBudget)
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

            var trails = Path.Combine(ScreenshotFolder, "trail");
            if (Directory.Exists(trails))
            {
                foreach (var empty in new DirectoryInfo(trails).GetDirectories().Where(d => !d.EnumerateFileSystemInfos().Any()))
                    empty.Delete();
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log($"Could not keep the screenshots within their budget: {e.Message}");
        }
    }

    internal string? Save(string folder, string prefix, string reason, bool log)
    {
        try
        {
            Directory.CreateDirectory(folder);
            var name = string.Concat(reason.Select(c => char.IsLetterOrDigit(c) ? c : '-')).Trim('-');
            var path = Path.Combine(folder, name.Length == 0 ? $"{prefix}.jpg" : $"{prefix}-{name[..Math.Min(name.Length, 60)]}.jpg");
            // Only the capture holds the bot up (a fraction of a second); the JPEG, the file and the budget's scan of the
            // folder (1 to 2 seconds together, before every first cast on arriving somewhere) are done in the background,
            // one after another.
            Screenshot shot;
            lock (_captureLock)
                shot = GameScreen.Capture(window.Handle);
            lock (_savingLock)
            {
                // (Off the flow, stage 60: its callbacks never take the bot's safe point.)
                _saving = D2Dotnet.Automation.World.DetachedStart.Run(() => _saving.ContinueWith(_ =>
                {
                    try
                    {
                        // The overlay drawn over it (the capture is of the game window alone).
                        if (BotDiagnostics.OverlayImages.Latest is { } frame)
                            shot = shot.WithLayer(frame.Width, frame.Height, frame.Pixels);
                        shot.SaveJpeg(path, quality: 80);
                        if (Interlocked.Increment(ref _savedSinceCheck) % 20 == 0)
                            KeepWithinBudget();
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                    {
                        Log($"No screenshot saved at {path}: {e.Message}");
                    }
                }, TaskScheduler.Default));
            }

            if (log)
                Log($"Screenshot: {path}");
            return path;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            Log($"No screenshot: {e.Message}");
            return null;
        }
    }
}
