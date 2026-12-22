using D2Dotnet.Automation.World;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Diagnostics;

// Stage 69 (step 3) of the architecture's migration: the SampleBot's ProofTrail moved here verbatim (its comments with it),
// taking the screenshots (IScreenshots) and the arrival guard (the area the character is in) rather than the bot; with it the
// bot's Proof (the key moment published), Failure (logged with a picture) and TrailFolder (Folder). Its lines go
// through ILogger in the same words.

/// <summary>
/// The run's screenshot trail (<c>--trail</c>), moved out of Bot.Diagnostics.cs (stage 16 of the architecture's migration):
/// one every few seconds, and one at each key moment, now taken on the bot's events rather than called for:
/// <see cref="KeyMoment"/> (what <see cref="Proof"/> publishes), <see cref="AreaEntered"/> ("arrived in ...") and
/// <see cref="CharacterDied"/> ("died"), as Bot.Player() took them. Nothing is taken until <see cref="Start"/>.
/// </summary>
public sealed partial class ProofTrail
{
    private readonly IScreenshots _screenshots;
    private readonly IAutomationEvents _events;
    private readonly AreaArrivalGuard _arrival;
    private readonly ILogger _logger;
    private int _trailCount;
    private Timer? _trailTimer;

    /// <summary>A trail of <paramref name="screenshots"/> taken on <paramref name="events"/>.</summary>
    /// <param name="screenshots">Where the pictures are taken and saved.</param>
    /// <param name="events">The key moments, arrivals and deaths (the heartbeat's guards publish them).</param>
    /// <param name="arrival">The area the character is in, named in each picture's file.</param>
    /// <param name="logger">The trail's and the failures' lines.</param>
    public ProofTrail(IScreenshots screenshots, IAutomationEvents events, AreaArrivalGuard arrival, ILogger<ProofTrail>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(screenshots);
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(arrival);
        (_screenshots, _events, _arrival) = (screenshots, events, arrival);
        _logger = (ILogger?)logger ?? NullLogger.Instance;
        events.Subscribe<KeyMoment>(e => Take(e.Moment, e.LogScreenshot));
        events.Subscribe<AreaEntered>(e => Take($"arrived in {e.Area}"));
        events.Subscribe<CharacterDied>(_ => Take("died"));
    }

    /// <summary>The folder of this run's screenshot trail, or null when there is none (see <see cref="Start"/>).</summary>
    public string? Folder { get; private set; }

    /// <summary>
    /// Starts a trail of screenshots for this run, as proof of what happened: one every <paramref name="seconds"/>, and
    /// one at each key moment (a boss found and killed, a quest done, a death...). They go in a folder of their own
    /// under screenshots/trail, numbered in order; trails older than two days are deleted, and the screenshots never
    /// take more than their budget (the oldest go first).
    /// </summary>
    /// <param name="seconds">Seconds between two regular pictures.</param>
    public void Start(int seconds)
    {
        var root = Path.Combine(_screenshots.Folder, "trail");
        Directory.CreateDirectory(root);
        foreach (var old in new DirectoryInfo(root).GetDirectories().Where(d => d.CreationTimeUtc < DateTime.UtcNow.AddDays(-2)))
        {
            try
            {
                old.Delete(recursive: true);
            }
            catch (IOException)
            {
            }
        }

        _screenshots.KeepWithinBudget();

        Folder = Path.Combine(root, $"{DateTime.Now:yyyyMMdd-HHmmss}");
        Directory.CreateDirectory(Folder);
        Log(_logger, $"Screenshot trail: {Folder} (every {seconds} s and at each key moment).");
        // (Off the flow, stage 60: its callbacks never take the bot's safe point.)
        _trailTimer = DetachedStart.Run(() => new Timer(_ => Take("", log: false), null, TimeSpan.FromSeconds(seconds), TimeSpan.FromSeconds(seconds)));
    }

    /// <summary>Stops the picture every few seconds (stage 65: as the host stops); the key moments are still taken.</summary>
    public void Stop() => _trailTimer?.Dispose();

    /// <summary>A screenshot in the trail, named after the moment (nothing when no trail is running).</summary>
    /// <param name="moment">The moment in a few words, or empty for the regular picture.</param>
    /// <param name="log">Whether the picture's path is logged.</param>
    public void Take(string moment, bool log = true)
    {
        if (Folder is not { } folder)
            return;
        var number = Interlocked.Increment(ref _trailCount);
        var area = _arrival.LastArea is { } a ? a.ToString() : "";
        _screenshots.Save(folder, $"{number:D4}-{DateTime.Now:HHmmss}-{area}", moment, log);
    }

    /// <summary>
    /// A screenshot in the trail, named after the moment (nothing when no trail is running): published as a
    /// <see cref="KeyMoment"/> on the events, which the trail takes.
    /// </summary>
    /// <param name="moment">The moment in a few words ("Duriel dead").</param>
    /// <param name="log">Whether the picture's path is logged.</param>
    // (Bot.Proof, moved verbatim at stage 69.)
    public void Proof(string moment, bool log = true) =>
        _events.Publish(new KeyMoment(moment, log));

    /// <summary>Logs a failure with a screenshot of it (in the trail when one runs), so it can be seen what went wrong.</summary>
    /// <param name="message">What failed, in a player's words.</param>
    // (Bot.Failure, moved verbatim at stage 69.)
    public void Failure(string message)
    {
        Log(_logger, message);
        if (Folder is null)
            _screenshots.ScreenshotLater(message);
        else
            Proof(message);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
