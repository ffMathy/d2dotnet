using D2Dotnet;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

// Stage 65 of docs/architecture.md: the bot's watchdogs and its screenshot trail as hosted services of the Generic Host.
// Their bodies moved verbatim from Bot.Diagnostics.cs (StartWatchdog, StartHeartbeatGapLog, StartHangProbe, StartIdleLog)
// and Program.cs (StartTrail); each starts when the GoalHost has the bot playing (RunningBot.Started, where Program.cs
// called them), on the bot's flow, and stops with the host. They stay the SampleBot's (the library never references
// Microsoft.Extensions.Hosting, section 3.1). Stage 69 (step 21): they take the game's services (its provider), was Bot.

/// <summary>
/// The bot in play, for the hosted services that watch it (stage 65): the <see cref="GoalHost"/> calls
/// <see cref="Started"/> once the game's provider is made, she is in a game and its clock's waits are the heartbeat's safe
/// points, on the bot's flow; each watcher registered with <see cref="OnStarted"/> (in its <c>StartAsync</c>, before the GoalHost runs)
/// starts then, in the order the host started them.
/// </summary>
internal sealed class RunningBot
{
    private readonly Lock _lock = new();
    private readonly List<Action<IServiceProvider>> _onStarted = [];

    /// <summary>The services of the game played (its provider), once <see cref="Started"/> was called.</summary>
    public IServiceProvider? Services { get; private set; }

    /// <summary>Calls <paramref name="start"/> with the game's services when the bot starts playing (at once if it already does).</summary>
    public void OnStarted(Action<IServiceProvider> start)
    {
        ArgumentNullException.ThrowIfNull(start);
        IServiceProvider? services;
        lock (_lock)
        {
            services = Services;
            if (services is null)
                _onStarted.Add(start);
        }

        if (services is not null)
            start(services);
    }

    /// <summary>The bot plays: each watcher registered is started with it, in order, on the caller's flow.</summary>
    public void Started(IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);
        Action<IServiceProvider>[] starts;
        lock (_lock)
        {
            Services = services;
            starts = [.. _onStarted];
            _onStarted.Clear();
        }

        foreach (var start in starts)
            start(services);
    }
}

/// <summary>
/// A watcher of the bot as a hosted service (stage 65): registers its start with <see cref="RunningBot"/> as the host
/// starts, and is told to stop as the host stops (its threads are background ones, and end with the process anyway).
/// </summary>
internal abstract class BotWatcher(RunningBot running) : IHostedService
{
    private readonly CancellationTokenSource _stopping = new();

    /// <summary>Cancelled as the host stops.</summary>
    protected CancellationToken Stopping => _stopping.Token;

    /// <summary>Starts watching the game played with <paramref name="services"/>, on the bot's flow.</summary>
    protected abstract void Start(IServiceProvider services);

    public Task StartAsync(CancellationToken cancellationToken)
    {
        running.OnStarted(Start);
        return Task.CompletedTask;
    }

    public virtual Task StopAsync(CancellationToken cancellationToken)
    {
        _stopping.Cancel();
        return Task.CompletedTask;
    }
}

/// <summary>
/// The watchdogs (moved from Bot.StartWatchdog and Bot.StartHeartbeatGapLog): a line with a screenshot when nothing was
/// logged and she did not move for <see cref="Seconds"/>, and the heartbeat's gaps of section 7.1.
/// </summary>
internal sealed class Watchdog(RunningBot running) : BotWatcher(running)
{
    /// <summary>How long nothing logged and no move is a hang.</summary>
    public const int Seconds = 45;

    private Timer? _watchdog;

    protected override void Start(IServiceProvider services)
    {
        StartWatchdog(services, Seconds);
        StartHeartbeatGapLog(services);
    }

    public override Task StopAsync(CancellationToken cancellationToken)
    {
        _watchdog?.Dispose();
        return base.StopAsync(cancellationToken);
    }

    /// <summary>
    /// Logs, with a screenshot, when nothing was logged for <paramref name="seconds"/>: the step the bot is in and the
    /// main thread's place, so a hang shows where it is.
    /// </summary>
    private void StartWatchdog(IServiceProvider services, int seconds = 45)
    {
        var (reader, reporter, trail) = (services.GetRequiredService<GameReader>(), services.GetRequiredService<IActivityReporter>(), services.GetRequiredService<ProofTrail>());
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

            trail.Failure($"Watchdog: nothing logged and no move for {seconds} s; the step is: {reporter.Step}.");
        }, null, TimeSpan.FromSeconds(seconds), TimeSpan.FromSeconds(seconds)));
    }

    /// <summary>
    /// The watchdog of section 7.1 of docs/architecture.md (stage 23): a thread that only reads, ten times a second, and
    /// logs "No heartbeat for 1.2 s in Step "..."." when the bot's heartbeat (a read of the player, or a clock wait on the
    /// bot's thread) went missing for over 500 ms while she was in play (in a game, alive, no load): a stretch in which
    /// the stop key, a death or a potion to drink could not be noticed.
    /// </summary>
    private void StartHeartbeatGapLog(IServiceProvider services)
    {
        var (reader, reporter, log, clock) = (services.GetRequiredService<GameReader>(), services.GetRequiredService<IActivityReporter>(),
            services.GetRequiredService<ActivityLog>(), services.GetRequiredService<IGameClock>());
        var monitor = new HeartbeatGapMonitor(services.GetRequiredService<Heartbeat>());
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

/// <summary>
/// Logs where the bot is when no input went out for 5 s with monsters within 12, out of town: she stood 24 s among
/// Death Maulers in the Bloody Foothills, 55% to dead, no potion drunk and nothing logged (moved from Bot.StartHangProbe).
/// </summary>
internal sealed class HangProbe(RunningBot running) : BotWatcher(running)
{
    protected override void Start(IServiceProvider services)
    {
        var (reader, reporter, inputs, log) = (services.GetRequiredService<GameReader>(), services.GetRequiredService<IActivityReporter>(),
            services.GetRequiredService<InputStats>(), services.GetRequiredService<ActivityLog>());
        var (monsters, screenshots, clock) = (services.GetRequiredService<MonsterQueries>(), services.GetRequiredService<IScreenshots>(), services.GetRequiredService<IGameClock>());
        var stopping = Stopping;
        var thread = new Thread(() =>
        {
            var (count, since, logged) = (inputs.Count, DateTime.UtcNow, false);
            AreaId? lastArea = null;
            while (!stopping.IsCancellationRequested)
            {
                clock.Sleep(TimeSpan.FromMilliseconds(500), "StartHangProbe");
                try
                {
                    // (A loading screen or a new area is no hang: it waited 8 s through a portal's load.)
                    var area = reader.ReadMainPlayer()?.Area;
                    if (inputs.Count != count || area != lastArea || reader.ReadMenus().LoadingScreen)
                    {
                        lastArea = area;
                        (count, since, logged) = (inputs.Count, DateTime.UtcNow, false);
                        continue;
                    }
                    if (logged || DateTime.UtcNow - since < TimeSpan.FromSeconds(5) || reader.ReadMainPlayer() is not { } me
                        || me.Area.IsTown() || !monsters.Enemies(me.Position, 12).Any())
                        continue;
                    logged = true;
                    log.Write($"Hang probe: no input for {(DateTime.UtcNow - since).TotalSeconds:F0} s with {monsters.Enemies(me.Position, 12).Count()} monsters within 12 (life {me.LifePercent}%); where: {reporter.Where}; the step: {reporter.Step}.");
                    screenshots.Screenshot("hang probe");
                }
                catch (Exception e) when (e is not AutomationInterruptedException)
                {
                    log.Write($"Hang probe: {e.Message}");
                }
            }
        }) { IsBackground = true, Name = "hang probe" };
        // (Off the flow, stage 60: its waits never take the bot's safe point.)
        DetachedStart.Run(thread.Start);
    }
}

/// <summary>
/// Logs every stretch of more than 100 ms in which she stands doing nothing (neutral: not walking, casting or hit)
/// once it ends, with how long and the steps the bot was in meanwhile: where the bot keeps her waiting. Since stage
/// 15 the line also names the clock's waits the bot's thread (the one that starts the log: the GoalHost's flow, as
/// <see cref="RunningBot.Started"/> runs there) stood in meanwhile, with the method that waited and how long it asked
/// for ("waits: Shop.ChooseOption, 300 ms"). Moved from Bot.StartIdleLog.
/// </summary>
internal sealed class IdleMonitor(RunningBot running) : BotWatcher(running)
{
    protected override void Start(IServiceProvider services)
    {
        var (reader, reporter, inputs, log, clock) = (services.GetRequiredService<GameReader>(), services.GetRequiredService<IActivityReporter>(),
            services.GetRequiredService<InputStats>(), services.GetRequiredService<ActivityLog>(), services.GetRequiredService<GameClock>());
        var stopping = Stopping;
        var botThread = Environment.CurrentManagedThreadId;
        var thread = new Thread(() =>
        {
            DateTime? since = null;
            var inTown = false;
            var areaAtStart = default(AreaId);
            var steps = new List<string>();
            var waits = new List<ClockWait>();
            var inputsAtStart = 0;
            while (!stopping.IsCancellationRequested)
            {
                clock.Sleep(TimeSpan.FromMilliseconds(50), "StartIdleLog");
                MainPlayer? player;
                try
                {
                    player = reader.ReadMainPlayer();
                }
                catch (Exception error) when (error is not AutomationInterruptedException)
                {
                    continue;
                }

                if (player is { IsIdle: true })
                {
                    if (since is null)
                        (since, inTown, areaAtStart, inputsAtStart) = (DateTime.UtcNow, player.Area.IsTown(), player.Area, inputs.Count);
                    var step = reporter.Step;
                    if (steps.Count == 0 || steps[^1] != step)
                        steps.Add(step);
                    if (clock.WaitOn(botThread) is { } wait && !waits.Contains(wait)) // (each wait once: its own instance)
                        waits.Add(wait);
                    continue;
                }

                if (since is { } start && (DateTime.UtcNow - start).TotalMilliseconds > 100)
                    // (In town, safe: shop and stash dialogs stand still by nature; marked apart from the field's idling.)
                    log.Write($"Idle {(DateTime.UtcNow - start).TotalMilliseconds:F0} ms{(player is { } now && now.Area != areaAtStart ? " across a load" : inTown ? " in town" : "")}: stopped {steps[0]}{(steps.Count > 1 ? $" / then {string.Join(" / ", steps.Skip(1).TakeLast(2))}" : "")}"
                        + IdleWaits(waits)
                        + $" [{inputs.Count - inputsAtStart} inputs in it{(inputs.Count > inputsAtStart ? $", the first {(inputs.LastAt - start).TotalMilliseconds:F0} ms in at the latest" : "")}].");
                since = null;
                steps.Clear();
                waits.Clear();
            }
        }) { IsBackground = true, Name = "Idle log" };
        // (Off the flow, stage 60: its waits never take the bot's safe point.)
        DetachedStart.Run(thread.Start);
    }

    // The clock's waits seen in an idle stretch, for its line: " (waits: Shop.ChooseOption, 300 ms; TalkTo, 50 ms x4)",
    // the same reason and length counted together, the three most frequent named; empty when there were none.
    internal static string IdleWaits(IReadOnlyCollection<ClockWait> waits)
    {
        if (waits.Count == 0)
            return "";
        var named = waits.GroupBy(w => (w.Why, w.Duration))
            .OrderByDescending(g => g.Count())
            .Select(g => g.Count() > 1 ? $"{g.First()} x{g.Count()}" : g.First().ToString())
            .ToList();
        return $" (waits: {string.Join("; ", named.Take(3))}{(named.Count > 3 ? $"; {named.Count - 3} more" : "")})";
    }
}

/// <summary>
/// The screenshot trail (<c>--trail</c>) as a hosted service: started with the bot when <see cref="BotOptions.Trail"/>
/// is set, a picture every <see cref="BotOptions.TrailSeconds"/> and at each key moment (<see cref="ProofTrail"/>); its
/// timer stops with the host.
/// </summary>
internal sealed class ProofTrailService(RunningBot running, BotOptions options) : BotWatcher(running)
{
    private ProofTrail? _trail;

    protected override void Start(IServiceProvider services)
    {
        if (!options.Trail)
            return;
        _trail = services.GetRequiredService<ProofTrail>();
        // (Stage 69, step 3: the library's ProofTrail.Start, was Bot.StartTrail.)
        _trail.Start(seconds: options.TrailSeconds);
    }

    public override Task StopAsync(CancellationToken cancellationToken)
    {
        _trail?.Stop();
        return base.StopAsync(cancellationToken);
    }
}
