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

    // (A forwarder to the reporter from stage 14 until stage 69, as the members below.)
    private static DateTime _lastLog
    {
        get => BotDiagnostics.Reporter.LastLogAt;
        set => BotDiagnostics.Reporter.LastLogAt = value;
    }

    /// <summary>What the bot is doing now, for the watchdog (see <see cref="StartWatchdog"/>).</summary>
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

    /// <summary>
    /// Logs, with a screenshot, when nothing was logged for <paramref name="seconds"/>: the step the bot is in and the
    /// main thread's place, so a hang shows where it is.
    /// </summary>
    public void StartWatchdog(int seconds = 45)
    {
        Point? lastPosition = null;
        // (Off the flow, stage 60: its callbacks never take the bot's safe point.)
        _watchdog = D2Dotnet.Automation.World.DetachedStart.Run(() => new Timer(_ =>
        {
            // A long quiet walk is not a hang: only standing still with nothing logged is.
            var position = reader.ReadMainPlayer()?.Position;
            var moved = position is { } p && lastPosition is { } q && p.DistanceTo(q) > 3;
            lastPosition = position;
            if (moved || DateTime.UtcNow - _lastLog < TimeSpan.FromSeconds(seconds))
                return;
            // (Nor is a new game's loading screen, or the menus before it: the game takes over a minute to make one.)
            if (position is null || reader.ReadMenus().LoadingScreen)
            {
                _lastLog = DateTime.UtcNow;
                return;
            }

            Failure($"Watchdog: nothing logged and no move for {seconds} s; the step is: {Step}.");
        }, null, TimeSpan.FromSeconds(seconds), TimeSpan.FromSeconds(seconds)));
    }

    private Timer? _watchdog;

    /// <summary>Where in the walk or the potion checks the bot is (for the hang probe: the step alone did not say).</summary>
    public static string Where
    {
        get => BotDiagnostics.Reporter.Where;
        set => BotDiagnostics.Reporter.Where = value;
    }

    /// <summary>
    /// Logs where the bot is when no input went out for 5 s with monsters within 12, out of town: she stood 24 s among
    /// Death Maulers in the Bloody Foothills, 55% to dead, no potion drunk and nothing logged.
    /// </summary>
    public void StartHangProbe()
    {
        var thread = new Thread(() =>
        {
            var (count, since, logged) = (InputCount, DateTime.UtcNow, false);
            AreaId? lastArea = null;
            while (true)
            {
                Clock.Sleep(TimeSpan.FromMilliseconds(500), "StartHangProbe");
                try
                {
                    // (A loading screen or a new area is no hang: it waited 8 s through a portal's load.)
                    var area = reader.ReadMainPlayer()?.Area;
                    if (InputCount != count || area != lastArea || reader.ReadMenus().LoadingScreen)
                    {
                        lastArea = area;
                        (count, since, logged) = (InputCount, DateTime.UtcNow, false);
                        continue;
                    }
                    if (logged || DateTime.UtcNow - since < TimeSpan.FromSeconds(5) || reader.ReadMainPlayer() is not { } me
                        || me.Area.IsTown() || !Enemies(me.Position, 12).Any())
                        continue;
                    logged = true;
                    Log($"Hang probe: no input for {(DateTime.UtcNow - since).TotalSeconds:F0} s with {Enemies(me.Position, 12).Count()} monsters within 12 (life {me.LifePercent}%); where: {Where}; the step: {Step}.");
                    Screenshot("hang probe");
                }
                catch (Exception e) when (e is not D2Dotnet.Automation.World.AutomationInterruptedException)
                {
                    Log($"Hang probe: {e.Message}");
                }
            }
        }) { IsBackground = true, Name = "hang probe" };
        // (Off the flow, stage 60: its waits never take the bot's safe point.)
        D2Dotnet.Automation.World.DetachedStart.Run(thread.Start);
    }

    /// <summary>
    /// The watchdog of section 7.1 of docs/architecture.md (stage 23): a thread that only reads, ten times a second, and
    /// logs "No heartbeat for 1.2 s in Step "..."." when the bot's heartbeat (a read of the player, or a clock wait on the
    /// bot's thread) went missing for over 500 ms while she was in play (in a game, alive, no load): a stretch in which
    /// the stop key, a death or a potion to drink could not be noticed.
    /// </summary>
    public void StartHeartbeatGapLog()
    {
        var monitor = new D2Dotnet.Automation.World.HeartbeatGapMonitor(Heart.Heartbeat);
        var thread = new Thread(() =>
        {
            while (true)
            {
                Clock.Sleep(TimeSpan.FromMilliseconds(100), "StartHeartbeatGapLog");
                bool inPlay;
                try
                {
                    inPlay = reader.ReadMainPlayer() is { } me && (me.GetStat(StatId.Life) ?? 0) > 0 && !reader.ReadMenus().LoadingScreen;
                }
                catch (Exception error) when (error is not D2Dotnet.Automation.World.AutomationInterruptedException)
                {
                    continue;
                }

                if (monitor.Observe(inPlay, Step) is { } line)
                    Log(line);
            }
        }) { IsBackground = true, Name = "heartbeat gaps" };
        // (Off the flow, stage 60: its waits never take the bot's safe point.)
        D2Dotnet.Automation.World.DetachedStart.Run(thread.Start);
    }

    /// <summary>
    /// Logs every stretch of more than 100 ms in which she stands doing nothing (neutral: not walking, casting or hit)
    /// once it ends, with how long and the steps the bot was in meanwhile: where the bot keeps her waiting. Since stage
    /// 15 the line also names the clock's waits the bot's thread (the one that starts the log) stood in meanwhile, with
    /// the method that waited and how long it asked for ("waits: Shop.ChooseOption, 300 ms").
    /// </summary>
    public void StartIdleLog()
    {
        var botThread = Environment.CurrentManagedThreadId;
        var thread = new Thread(() =>
        {
            DateTime? since = null;
            var inTown = false;
            var areaAtStart = default(AreaId);
            var steps = new List<string>();
            var waits = new List<D2Dotnet.Automation.World.ClockWait>();
            var inputsAtStart = 0;
            while (true)
            {
                Clock.Sleep(TimeSpan.FromMilliseconds(50), "StartIdleLog");
                MainPlayer? player;
                try
                {
                    player = reader.ReadMainPlayer();
                }
                catch (Exception error) when (error is not D2Dotnet.Automation.World.AutomationInterruptedException)
                {
                    continue;
                }

                if (player is { IsIdle: true })
                {
                    if (since is null)
                        (since, inTown, areaAtStart, inputsAtStart) = (DateTime.UtcNow, player.Area.IsTown(), player.Area, InputCount);
                    var step = Step;
                    if (steps.Count == 0 || steps[^1] != step)
                        steps.Add(step);
                    if (Clock.WaitOn(botThread) is { } wait && !waits.Contains(wait)) // (each wait once: its own instance)
                        waits.Add(wait);
                    continue;
                }

                if (since is { } start && (DateTime.UtcNow - start).TotalMilliseconds > 100)
                    // (In town, safe: shop and stash dialogs stand still by nature; marked apart from the field's idling.)
                    Log($"Idle {(DateTime.UtcNow - start).TotalMilliseconds:F0} ms{(player is { } now && now.Area != areaAtStart ? " across a load" : inTown ? " in town" : "")}: stopped {steps[0]}{(steps.Count > 1 ? $" / then {string.Join(" / ", steps.Skip(1).TakeLast(2))}" : "")}"
                        + IdleWaits(waits)
                        + $" [{InputCount - inputsAtStart} inputs in it{(InputCount > inputsAtStart ? $", the first {(LastInputAt - start).TotalMilliseconds:F0} ms in at the latest" : "")}].");
                since = null;
                steps.Clear();
                waits.Clear();
            }
        }) { IsBackground = true, Name = "Idle log" };
        // (Off the flow, stage 60: its waits never take the bot's safe point.)
        D2Dotnet.Automation.World.DetachedStart.Run(thread.Start);
    }

    // The clock's waits seen in an idle stretch, for its line: " (waits: Shop.ChooseOption, 300 ms; TalkTo, 50 ms x4)",
    // the same reason and length counted together, the three most frequent named; empty when there were none.
    internal static string IdleWaits(IReadOnlyCollection<D2Dotnet.Automation.World.ClockWait> waits)
    {
        if (waits.Count == 0)
            return "";
        var named = waits.GroupBy(w => (w.Why, w.Duration))
            .OrderByDescending(g => g.Count())
            .Select(g => g.Count() > 1 ? $"{g.First()} x{g.Count()}" : g.First().ToString())
            .ToList();
        return $" (waits: {string.Join("; ", named.Take(3))}{(named.Count > 3 ? $"; {named.Count - 3} more" : "")})";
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
                        if (Overlay.Frame() is { } frame)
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
