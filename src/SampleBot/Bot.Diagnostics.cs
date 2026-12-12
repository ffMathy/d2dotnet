using D2Dotnet;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.Windows;
using Microsoft.Extensions.DependencyInjection;

internal sealed partial class Bot
{
    /// <summary>Logs a failure with a screenshot of it (in the trail when one runs), so it can be seen what went wrong.</summary>
    // (Stage 69, step 3: the library's ProofTrail.Failure, moved verbatim; a forwarder while the seams and the SampleBot's
    // files call it.)
    public void Failure(string message) => Heart.Trail.Failure(message);

    // (Stage 69, step 3: Timed, unused since its callers moved into the library (the Walker's SlowTimer), was deleted; the
    // time from arriving in an area to her first move there, NoteFirstMove, is the AreaArrivalGuard's.)

    // (Stage 69: the body moved verbatim to the library's Diagnostics.ActivityLog, the instance the game's provider
    // registers; a static forwarder while the town and quest files log through it.)
    public static void Log(string message) => BotDiagnostics.Log.Write(message);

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
    /// The game window's pictures (stage 69, step 3: the library's GameScreenshots, registered by AddWindowsGameInput; was
    /// Screenshot, Save, ScreenshotFolder, ScreenshotBudget, KeepWithinBudget and FlushScreenshots here).
    /// </summary>
    public IScreenshots Screenshots => field ??= _services.GetRequiredService<IScreenshots>();

    /// <summary>
    /// Saves a picture of the game window to %LOCALAPPDATA%\D2Dotnet\screenshots, named after the time and
    /// <paramref name="reason"/>, and logs where; for seeing afterwards what went wrong. Returns the path, or null when
    /// the picture could not be taken.
    /// </summary>
    // (Stage 69, step 3: the GameScreenshots'; a forwarder while the seams and the SampleBot's files call it.)
    public string? Screenshot(string reason) => Screenshots.Screenshot(reason);

    // ---- The screenshot trail ----

    // (Stage 69, step 3: TrailFolder and StartTrail are the library's ProofTrail's, Folder and Start, reached through
    // Heart.Trail.)

    /// <summary>
    /// A screenshot in the trail, named after the moment (nothing when no trail is running): published as a
    /// <see cref="KeyMoment"/> on the bot's events, which the <see cref="ProofTrail"/> takes.
    /// </summary>
    // (Stage 69, step 3: the ProofTrail's; a forwarder while the SampleBot's files call it.)
    public void Proof(string moment, bool log = true) => Heart.Trail.Proof(moment, log);

    /// <summary>The quest log pictured (stage 69, step 3: the library's QuestLogProof, was ProofQuestLog's body here).</summary>
    public QuestLogProof QuestLog => field ??= _services.GetRequiredService<QuestLogProof>();

    /// <summary>Opens the quest log, pictures it in the trail (or as a plain screenshot without one), and closes it: proof of a quest's state.</summary>
    // (Stage 69, step 3: the QuestLogProof's; a forwarder while the seams and the SampleBot's files call it.)
    public void ProofQuestLog(string moment) => QuestLog.Take(moment);

    /// <summary>
    /// What a walk stalls on, as the game sees the input (stage 69, step 3: the library's StallDiagnostics, registered by
    /// AddWindowsGameInput; was StallInput and ILegacyMovement.WatchInput's snapshot here).
    /// </summary>
    public StallDiagnostics Stalls => field ??= _services.GetRequiredService<StallDiagnostics>();
}
