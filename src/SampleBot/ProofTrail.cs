using D2Dotnet.Automation.Diagnostics;

/// <summary>
/// The run's screenshot trail (<c>--trail</c>), moved out of Bot.Diagnostics.cs (stage 16 of docs/architecture.md):
/// one every few seconds, and one at each key moment, now taken on the bot's events rather than called for:
/// <see cref="KeyMoment"/> (what <see cref="Bot.Proof"/> publishes), <see cref="AreaEntered"/> ("arrived in ...") and
/// <see cref="CharacterDied"/> ("died"), as Bot.Player() took them. Nothing is taken until <see cref="Start"/>.
/// </summary>
internal sealed class ProofTrail
{
    private readonly Bot _bot;
    private int _trailCount;
    private Timer? _trailTimer;

    public ProofTrail(Bot bot, IAutomationEvents events)
    {
        _bot = bot;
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
    /// take more than <see cref="Bot.ScreenshotBudget"/> (the oldest go first).
    /// </summary>
    public void Start(int seconds)
    {
        var root = Path.Combine(Bot.ScreenshotFolder, "trail");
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

        Bot.KeepWithinBudget();

        Folder = Path.Combine(root, $"{DateTime.Now:yyyyMMdd-HHmmss}");
        Directory.CreateDirectory(Folder);
        Bot.Log($"Screenshot trail: {Folder} (every {seconds} s and at each key moment).");
        // (Off the flow, stage 60: its callbacks never take the bot's safe point.)
        _trailTimer = D2Dotnet.Automation.World.DetachedStart.Run(() => new Timer(_ => Take("", log: false), null, TimeSpan.FromSeconds(seconds), TimeSpan.FromSeconds(seconds)));
    }

    /// <summary>Stops the picture every few seconds (stage 65: as the host stops); the key moments are still taken.</summary>
    public void Stop() => _trailTimer?.Dispose();

    /// <summary>A screenshot in the trail, named after the moment (nothing when no trail is running).</summary>
    public void Take(string moment, bool log = true)
    {
        if (Folder is not { } folder)
            return;
        var number = Interlocked.Increment(ref _trailCount);
        var area = _bot.LastArea is { } a ? a.ToString() : "";
        _bot.Save(folder, $"{number:D4}-{DateTime.Now:HHmmss}-{area}", moment, log);
    }
}
