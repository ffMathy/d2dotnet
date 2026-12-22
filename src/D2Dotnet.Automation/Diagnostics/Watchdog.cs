using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;

namespace D2Dotnet.Automation.Diagnostics;

// Stage 69 (step 22) of the architecture's migration: the SampleBot's hosted service moved here verbatim (its body was
// Bot.Diagnostics.cs's until stage 65); it takes its services from the container and is started by GameWatchers.

/// <summary>
/// The watchdogs (moved from Bot.StartWatchdog and Bot.StartHeartbeatGapLog): a line with a screenshot when nothing was
/// logged and the character did not move for <see cref="Seconds"/>, and the heartbeat's gaps of section 7.1.
/// </summary>
public sealed class Watchdog(GameReader reader, IActivityReporter reporter, ActivityLog log, IGameClock clock, Heartbeat heartbeat, ProofTrail trail)
    : GameWatcher
{
    /// <summary>How long nothing logged and no move is a hang.</summary>
    public const int Seconds = 45;

    /// <summary>
    /// How long without a heartbeat while the character is in play ends the run (<see cref="FlowHung"/>): the stuck watchdog's five
    /// minutes, which it cannot keep itself then, as it runs at the beats. (09:06, 17 December 2026: the character stood in the Arcane
    /// Sanctuary beside the Ghoul Lords the character had killed for over ten minutes, nothing logged, no beat, the stuck watchdog
    /// silent.)
    /// </summary>
    public static readonly TimeSpan HungAfter = TimeSpan.FromMinutes(5);

    private bool _toldHung;

    /// <summary>Where <see cref="FlowHung"/> is published; null: nowhere (the line is logged all the same).</summary>
    public IAutomationEvents? Events { get; init; }

    /// <summary>The input whose sender the line names (who holds its gate, who waits); null: not named.</summary>
    public Steps.InstrumentedGameInput? Input { get; init; }

    private Timer? _watchdog;

    /// <inheritdoc />
    public override void Start()
    {
        StartWatchdog(Seconds);
        StartHeartbeatGapLog();
    }

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _watchdog?.Dispose();
        base.Dispose(disposing);
    }

    /// <summary>
    /// Logs, with a screenshot, when nothing was logged for <paramref name="seconds"/>: the step the bot is in and the
    /// main thread's place, so a hang shows where it is.
    /// </summary>
    private void StartWatchdog(int seconds)
    {
        Point? lastPosition = null;
        // (Off the flow, stage 60: its callbacks never take the bot's safe point.)
        _watchdog = DetachedStart.Run(() => new Timer(_ =>
        {
            // A long quiet walk is not a hang: only standing still with nothing logged is.
            var position = reader.ReadMainPlayer()?.Position;
            var moved = position is { } p && lastPosition is { } q && p.DistanceTo(q) > 3;
            lastPosition = position;
            if (moved || DateTime.UtcNow - reporter.LastLogAt < TimeSpan.FromSeconds(seconds))
                return;
            // (Nor is a new game's loading screen, or the menus before it: the game takes over a minute to make one.)
            if (position is null || reader.ReadMenus().LoadingScreen)
            {
                reporter.LastLogAt = DateTime.UtcNow;
                return;
            }

            // (Where the flow is: in which wait, or awaiting outside the clock; and how long since its last beat.)
            var sinceBeat = DateTimeOffset.UtcNow - heartbeat.LastBeat;
            var flow = clock is GameClock game ? $"; the flow is {game.FlowNow}" : "";
            var gate = Input?.Gate is { Length: > 0 } sending ? $"; input: {sending}" : "";
            var line = $"Watchdog: nothing logged and no move for {seconds} s; the step is: {reporter.Step}; where: {reporter.Where}{flow}{gate}; its last beat {sinceBeat.TotalSeconds:0} s ago.";
            trail.Failure(line);
            if (sinceBeat < HungAfter || _toldHung || Events is not { } events)
                return;
            _toldHung = true;
            events.Publish(new FlowHung($"Hung: no heartbeat for {sinceBeat.TotalMinutes:0} minutes in play ({line[10..]})"));
        }, null, TimeSpan.FromSeconds(seconds), TimeSpan.FromSeconds(seconds)));
    }

    /// <summary>
    /// The watchdog of section 7.1 of the architecture's migration (stage 23): a thread that only reads, ten times a second, and
    /// logs "No heartbeat for 1.2 s in Step "..."." when the bot's heartbeat (a read of the player, or a clock wait on the
    /// bot's thread) went missing for over 500 ms while the character was in play (in a game, alive, no load): a stretch in which
    /// the stop key, a death or a potion to drink could not be noticed.
    /// </summary>
    private void StartHeartbeatGapLog()
    {
        var monitor = new HeartbeatGapMonitor(heartbeat);
        var stopping = Stopping;
        var thread = new Thread(() =>
        {
            while (!stopping.IsCancellationRequested)
            {
                clock.Sleep(TimeSpan.FromMilliseconds(100), "StartHeartbeatGapLog");
                bool inPlay;
                try
                {
                    inPlay = reader.ReadMainPlayer() is { } me && (me.GetStat(StatId.Life) ?? 0) > 0 && !reader.ReadMenus().LoadingScreen;
                }
                catch (Exception error) when (error is not AutomationInterruptedException)
                {
                    continue;
                }

                if (monitor.Observe(inPlay, reporter.Step) is { } line)
                    log.Write(line);
            }
        }) { IsBackground = true, Name = "heartbeat gaps" };
        // (Off the flow, stage 60: its waits never take the bot's safe point.)
        DetachedStart.Run(thread.Start);
    }
}
