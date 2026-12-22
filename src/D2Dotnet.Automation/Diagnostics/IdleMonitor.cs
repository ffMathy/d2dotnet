using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;

namespace D2Dotnet.Automation.Diagnostics;

// Stage 69 (step 22) of the architecture's migration: the SampleBot's hosted service moved here verbatim (its body was
// Bot.Diagnostics.cs's until stage 65); it takes its services from the container and is started by GameWatchers.

/// <summary>
/// Logs every stretch of more than 100 ms in which the character stands doing nothing (neutral: not walking, casting or hit)
/// once it ends, with how long and the steps the bot was in meanwhile: where the bot keeps their waiting. Since stage
/// 15 the line also names the clock's waits the bot's thread (the one that starts the log: the GoalHost's flow, as
/// <see cref="GameWatchers.Start"/> runs there) stood in meanwhile, with the method that waited and how long it asked
/// for ("waits: Shop.ChooseOption, 300 ms"). Moved from Bot.StartIdleLog.
/// </summary>
public sealed class IdleMonitor(GameReader reader, IActivityReporter reporter, InputStats inputs, ActivityLog log, IGameClock clock)
    : GameWatcher
{
    /// <inheritdoc />
    public override void Start()
    {
        var stopping = Stopping;
        var botThread = Environment.CurrentManagedThreadId;
        var flowClock = clock as GameClock;
        var thread = new Thread(() =>
        {
            DateTime? since = null;
            var inTown = false;
            var areaAtStart = default(AreaId);
            var steps = new List<string>();
            // (The time in each step: the line's first and last steps hid where it went, "stopped opening Lysander's
            // dialog / then walking to Fara" over 8 s that were mostly the trade at Lysander's, run2943.)
            var stepTimes = new Dictionary<string, double>();
            var lastTick = DateTime.UtcNow;
            var waits = new List<ClockWait>();
            var inputsAtStart = 0;
            // (Whether the game showed its loading screen in the stretch: their area changes early under it, so the area alone
            // missed most loads, "Idle 1062 ms ... clicking the way into Den of Evil" over a 1029 ms loading screen, run3611.)
            var loaded = false;
            var totals = new IdleTotals();
            while (!stopping.IsCancellationRequested)
            {
                clock.Sleep(TimeSpan.FromMilliseconds(50), "StartIdleLog");
                var tick = DateTime.UtcNow;
                var sinceTick = (tick - lastTick).TotalMilliseconds;
                lastTick = tick;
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
                    try
                    {
                        loaded |= reader.ReadMenus().LoadingScreen;
                    }
                    catch (Exception error) when (error is not AutomationInterruptedException)
                    {
                    }

                    var step = reporter.Step;
                    if (steps.Count == 0 || steps[^1] != step)
                        steps.Add(step);
                    stepTimes[step] = stepTimes.GetValueOrDefault(step) + sinceTick;
                    if (clock.WaitOn(botThread) is { } wait && !waits.Contains(wait)) // (each wait once: its own instance)
                        waits.Add(wait);
                    // (And the flow's: since the routines are awaited, the flow resumes on pool threads, and the starting thread's
                    // waits were all that was named: 2 to 3 s idle with 50 ms of waits named, run3534 12:15:56.)
                    if (flowClock?.FlowWait is { } flowWait && !waits.Contains(flowWait))
                        waits.Add(flowWait);
                    continue;
                }

                if (since is { } start && (DateTime.UtcNow - start).TotalMilliseconds > 100)
                {
                    // (In town, safe: shop and stash dialogs stand still by nature; marked apart from the field's idling.)
                    log.Write($"Idle {(DateTime.UtcNow - start).TotalMilliseconds:F0} ms{(loaded || player is { } now && now.Area != areaAtStart ? " across a load" : inTown ? " in town" : "")}: stopped {steps[0]}{(steps.Count > 1 ? $" / then {string.Join(" / ", steps.Skip(1).TakeLast(2))}" : "")}"
                        + IdleWaits(waits)
                        + MostOfIt(stepTimes, steps.Count)
                        + $" [{inputs.Count - inputsAtStart} inputs in it{(inputs.Count > inputsAtStart ? $", the first {(inputs.LastAt - start).TotalMilliseconds:F0} ms in at the latest" : "")}].");
                    totals.Add(loaded || player is { } then && then.Area != areaAtStart ? "a load" : MostWaitedFor(waits), DateTime.UtcNow - start, DateTime.UtcNow);
                    if (totals.Line(DateTime.UtcNow) is { } line)
                        log.Write(line);
                }

                since = null;
                loaded = false;
                steps.Clear();
                stepTimes.Clear();
                waits.Clear();
            }
        }) { IsBackground = true, Name = "Idle log" };
        // (Off the flow, stage 60: its waits never take the bot's safe point.)
        DetachedStart.Run(thread.Start);
    }

    /// <summary>
    /// The three steps most of an idle stretch of several steps went in, longest first, for its line: " Most of it in: buying at Lysander's (6100
    /// ms)"; empty for a stretch of one step (its line names it already).
    /// </summary>
    /// <param name="stepTimes">The milliseconds seen in each step.</param>
    /// <param name="steps">How many steps the stretch went through.</param>
    public static string MostOfIt(IReadOnlyDictionary<string, double> stepTimes, int steps)
    {
        ArgumentNullException.ThrowIfNull(stepTimes);
        // (The three longest, not the longest alone: 687 ms between a pick-up and the next teleport named 186 ms of it, and
        // where the other 500 went was not said, 17 December 2026.)
        return steps > 1 && stepTimes.Count > 0
            ? $" Most of it in: {string.Join(", ", stepTimes.OrderByDescending(t => t.Value).Take(3).Select(t => FormattableString.Invariant($"{t.Key} ({t.Value:F0} ms)")))}."
            : "";
    }

    /// <summary>The name of the wait seen most in an idle stretch; "no wait seen" when there was none (their own thinking, or the game's).</summary>
    public static string MostWaitedFor(IReadOnlyCollection<ClockWait> waits)
    {
        ArgumentNullException.ThrowIfNull(waits);
        return waits.GroupBy(w => w.Why).MaxBy(g => g.Sum(w => w.Duration.TotalMilliseconds))?.Key ?? "no wait seen";
    }

    /// <summary>
    /// The clock's waits seen in an idle stretch, for its line: " (waits: Shop.ChooseOption, 300 ms; TalkTo, 50 ms x4)",
    /// the same reason and length counted together, the three most frequent named; empty when there were none.
    /// </summary>
    /// <param name="waits">The waits, each once.</param>
    public static string IdleWaits(IReadOnlyCollection<ClockWait> waits)
    {
        ArgumentNullException.ThrowIfNull(waits);
        if (waits.Count == 0)
            return "";
        var named = waits.GroupBy(w => (w.Why, w.Duration))
            .OrderByDescending(g => g.Count())
            .Select(g => g.Count() > 1 ? $"{g.First()} x{g.Count()}" : g.First().ToString())
            .ToList();
        return $" (waits: {string.Join("; ", named.Take(3))}{(named.Count > 3 ? $"; {named.Count - 3} more" : "")})";
    }
}
