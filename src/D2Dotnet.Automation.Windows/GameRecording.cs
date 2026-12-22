using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.World;
using D2Dotnet.Screen;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Windows;

/// <summary>Whether the run keeps a recording of its last seconds, and how many.</summary>
public sealed class GameRecordingOptions
{
    /// <summary>Whether the recording runs with the bot; off by default.</summary>
    public bool Enabled { get; set; }

    /// <summary>How many seconds are kept: 10 unless set.</summary>
    public int Seconds { get; set; } = 10;

    /// <summary>
    /// How many frames a second are taken at most: 1 unless set. (Taken back to back, a frame every 340 ms of a 4500 by 3000
    /// window, the bot used near a quarter of the computer beside the game, and the user found it laggy, 17 December 2026.)
    /// </summary>
    public double FramesPerSecond { get; set; } = 1;
}

/// <summary>
/// The game window's last <see cref="GameRecordingOptions.Seconds"/>, overlay and all, kept as frames at a quarter of its size, at most
/// <see cref="GameRecordingOptions.FramesPerSecond"/> (one a second unless set). Written out
/// (<see cref="Dump"/>) into <c>screenshots\recordings\&lt;time&gt;-&lt;reason&gt;</c>: a second after every death, whenever
/// the file <see cref="RequestFile"/> appears (its text the reason; a watch writes it), and when code asks.
/// </summary>
public sealed partial class GameRecording : GameWatcher, IScreenRecording
{
    /// <summary>
    /// How many times each frame is halved (<see cref="GameScreenshots.Capture"/>): a quarter of the window's width and height.
    /// Halved once, a 4500 by 3000 window gave frames of 470 KB that took some 600 ms each to make (16 in 10 s, 17 December
    /// 2026); 1125 by 750 still shows them, the monsters and the panel.
    /// </summary>
    public const int Halvings = 2;

    /// <summary>The request file's name in the bot's data folder.</summary>
    public const string RequestFileName = "dump-recording";

    // A death is written out this long after it, with what followed it (the fall, the screen after).
    private static readonly TimeSpan AfterDeath = TimeSpan.FromSeconds(1);

    private const int Quality = 70;

    private readonly Func<Screenshot> _capture;
    private readonly string _folder;
    private readonly GameRecordingOptions _options;
    private readonly IGameClock _clock;
    private readonly ILogger _logger;
    private readonly Queue<(DateTime At, byte[] Jpeg)> _frames = new();
    private readonly Lock _gate = new();
    private volatile bool _stopped;
    private Thread? _thread;
    private long _framesTaken;
    private double _msTaken, _msCapture;

    /// <summary>A recording of what <paramref name="capture"/> takes.</summary>
    /// <param name="capture">The game window at the size kept, with the overlay (<see cref="GameScreenshots.Capture"/>, halved <see cref="Halvings"/> times).</param>
    /// <param name="screenshots">The screenshots' folder: the dumps go into its <c>recordings</c> folder, within its budget.</param>
    /// <param name="dataFolder">The bot's data folder, where the request file is looked for.</param>
    /// <param name="events">Their deaths.</param>
    /// <param name="options">Whether it runs, and how long it keeps.</param>
    /// <param name="clock">The frames' times, and the waits.</param>
    /// <param name="logger">Where each dump is.</param>
    public GameRecording(Func<Screenshot> capture, string screenshots, string dataFolder, IAutomationEvents events, GameRecordingOptions options,
        IGameClock clock, ILogger<GameRecording>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(capture);
        ArgumentException.ThrowIfNullOrEmpty(screenshots);
        ArgumentException.ThrowIfNullOrEmpty(dataFolder);
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(clock);
        (_capture, _folder, _options, _clock) = (capture, Path.Combine(screenshots, "recordings"), options, clock);
        RequestFile = Path.Combine(dataFolder, RequestFileName);
        _logger = (ILogger?)logger ?? NullLogger.Instance;
        events.Subscribe<CharacterDied>(_ => DumpLater("died", AfterDeath));
    }

    /// <summary>The file whose appearance asks for a dump, its text the reason; deleted once taken.</summary>
    public string RequestFile { get; }

    /// <inheritdoc />
    public override void Start()
    {
        if (!_options.Enabled || _thread is not null)
            return;
        // (Its own thread, below the bot's: the capture blocks some 250 ms for the window's next frame.)
        _thread = new Thread(Run) { IsBackground = true, Name = "GameRecording", Priority = ThreadPriority.BelowNormal };
        _thread.Start();
        Log(_logger, $"Recording the last {_options.Seconds} s of the game all the time; written out at each death, and when {RequestFile} appears.");
    }

    /// <inheritdoc />
    public string? Dump(string reason)
    {
        ArgumentNullException.ThrowIfNull(reason);
        (DateTime At, byte[] Jpeg)[] frames;
        lock (_gate)
            frames = [.. _frames];
        if (frames.Length == 0)
            return null;
        var name = string.Concat(reason.Select(c => char.IsLetterOrDigit(c) ? c : '-')).Trim('-');
        var folder = Path.Combine(_folder, $"{DateTime.Now:yyyyMMdd-HHmmss}{(name.Length == 0 ? "" : "-" + name[..Math.Min(name.Length, 60)])}");
        try
        {
            Directory.CreateDirectory(folder);
            for (var i = 0; i < frames.Length; i++)
                File.WriteAllBytes(Path.Combine(folder, $"{i + 1:D3}-{frames[i].At.ToLocalTime():HHmmss-fff}.jpg"), frames[i].Jpeg);
            var seconds = (frames[^1].At - frames[0].At).TotalSeconds;
            Log(_logger, $"Recording of \"{reason}\": {frames.Length} frames over {seconds:F1} s in {folder}.");
            return folder;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log(_logger, $"No recording of \"{reason}\": {e.Message}");
            return null;
        }
    }

    private void DumpLater(string reason, TimeSpan after) =>
        // (Off the flow: its callback never takes the bot's safe point.)
        _ = DetachedStart.Run(async () =>
        {
            await _clock.DelayAsync(after, "GameRecording.AfterDeath").ConfigureAwait(false);
            Dump(reason);
        });

    private void Run()
    {
        while (!_stopped)
        {
            var started = _clock.Time.GetTimestamp();
            try
            {
                var shot = _capture();
                _msCapture += _clock.Time.GetElapsedTime(started).TotalMilliseconds;
                using var jpeg = new MemoryStream();
                shot.WriteJpeg(jpeg, Quality);
                var now = _clock.Time.GetUtcNow().UtcDateTime;
                lock (_gate)
                {
                    _frames.Enqueue((now, jpeg.ToArray()));
                    while (_frames.Count > 0 && now - _frames.Peek().At > TimeSpan.FromSeconds(_options.Seconds))
                        _frames.Dequeue();
                }
            }
            catch (Exception e) when (e is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                // (No window for a moment, a loading screen: the next frame is tried.)
                _clock.Sleep(TimeSpan.FromMilliseconds(250), "GameRecording.NoWindow");
            }

            // What a frame costs, once: the capture's wait for the window, the halving and the JPEG.
            var took = _clock.Time.GetElapsedTime(started);
            _msTaken += took.TotalMilliseconds;
            // (The rest of the frame's time left to the game: no more than FramesPerSecond.)
            if (TimeSpan.FromSeconds(1 / Math.Max(0.1, _options.FramesPerSecond)) - took is var rest && rest > TimeSpan.Zero)
                _clock.Sleep(rest, "GameRecording.Pace");
            if (++_framesTaken == 40)
                Log(_logger, $"Recording: a frame takes {_msTaken / _framesTaken:F0} ms, {_msCapture / _framesTaken:F0} of them the capture with its halving and overlay, the rest its JPEG.");
            Requested();
        }
    }

    // The request file: taken, deleted, and its text the reason.
    private void Requested()
    {
        if (!File.Exists(RequestFile))
            return;
        string reason;
        try
        {
            reason = File.ReadAllText(RequestFile).Trim();
            File.Delete(RequestFile);
        }
        catch (IOException)
        {
            return; // (Still being written: taken at the next frame.)
        }

        Dump(reason.Length == 0 ? "asked for" : reason);
    }

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        _stopped = true;
        base.Dispose(disposing);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
