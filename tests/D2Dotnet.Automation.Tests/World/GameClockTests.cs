using System.Diagnostics;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.World;
using D2Dotnet.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

namespace D2Dotnet.Automation.Tests.World;

/// <summary>
/// The game clock of stage 15 of the architecture's migration: a wait lasts what it was asked on the clock's time (a fake one
/// the test moves), is seen on its thread while it runs, is measured when it ends (an Idle line at Debug for a wait of
/// 200 ms or more, a Slow line when it overran by more than 200 ms), observes cancellation, and on the system's clock
/// is the same wait as Thread.Sleep (also its exception for a negative duration). The SampleBot waits only through it.
/// </summary>
[Collection(nameof(RealTimeTests))]
public sealed class GameClockTests
{
    private sealed class ListLogger : ILogger<GameClock>
    {
        public List<(LogLevel Level, string Message)> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            lock (Lines)
                Lines.Add((logLevel, formatter(state, exception)));
        }
    }

    // A thread of its own that makes the wait (as the bot's thread does), and what it threw.
    private sealed class Sleeper
    {
        private readonly Thread _thread;

        public Sleeper(Action wait)
        {
            _thread = new Thread(() =>
            {
                try
                {
                    wait();
                }
                catch (Exception e)
                {
                    Thrown = e;
                }
            }) { IsBackground = true };
            _thread.Start();
        }

        public int Id => _thread.ManagedThreadId;

        public Exception? Thrown { get; private set; }

        public bool Done(int milliseconds) => _thread.Join(milliseconds);
    }

    // Waits (at most 5 s) until the clock shows a wait on the sleeper's thread.
    private static ClockWait WaitingOn(GameClock clock, Sleeper sleeper)
    {
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed < TimeSpan.FromSeconds(5))
        {
            if (clock.WaitOn(sleeper.Id) is { } wait)
                return wait;
            Thread.Yield();
        }

        throw new TimeoutException("The clock never showed the wait.");
    }

    [Fact]
    public void A_sleep_lasts_what_was_asked_on_the_clocks_time()
    {
        var time = new FakeTimeProvider();
        var log = new ListLogger();
        var clock = new GameClock(time, log);
        var sleeping = new Sleeper(() => clock.Sleep(TimeSpan.FromMilliseconds(300), "Shop.ChooseOption"));

        var wait = WaitingOn(clock, sleeping);
        Assert.Equal("Shop.ChooseOption", wait.Why);
        Assert.Equal(TimeSpan.FromMilliseconds(300), wait.Duration);
        Assert.Equal(time.GetUtcNow(), wait.StartedAt);
        Assert.Equal("Shop.ChooseOption, 300 ms", wait.ToString());

        time.Advance(TimeSpan.FromMilliseconds(299));
        Assert.False(sleeping.Done(100));
        time.Advance(TimeSpan.FromMilliseconds(1));
        Assert.True(sleeping.Done(5000));

        Assert.Null(clock.WaitOn(sleeping.Id));
        // A deliberate wait of 200 ms or more: an Idle line at Debug (the bot's log shows Information and up), no Slow.
        Assert.Equal([(LogLevel.Debug, "Idle: a wait of 300 ms in Shop.ChooseOption.")], log.Lines);
    }

    [Fact]
    public void A_short_wait_on_time_logs_nothing()
    {
        var time = new FakeTimeProvider();
        var log = new ListLogger();
        var clock = new GameClock(time, log);
        var sleeping = new Sleeper(() => clock.Sleep(TimeSpan.FromMilliseconds(50), "Bot.Press"));
        WaitingOn(clock, sleeping);
        time.Advance(TimeSpan.FromMilliseconds(50));
        Assert.True(sleeping.Done(5000));
        Assert.Empty(log.Lines);
    }

    [Fact]
    public void A_wait_that_overran_by_over_200_ms_is_a_slow_line_with_its_reason()
    {
        var time = new FakeTimeProvider();
        var log = new ListLogger();
        var clock = new GameClock(time, log);
        var sleeping = new Sleeper(() => clock.Sleep(TimeSpan.FromMilliseconds(50), "WalkToCore"));
        WaitingOn(clock, sleeping);
        // The thread was held up: the time jumps 450 ms past the 50 asked.
        time.Advance(TimeSpan.FromMilliseconds(500));
        Assert.True(sleeping.Done(5000));
        Assert.Equal([(LogLevel.Information, "Slow: the wait in WalkToCore took 500 ms (50 ms asked).")], log.Lines);
    }

    [Fact]
    public void A_cancelled_sleep_throws_and_is_no_longer_seen()
    {
        var time = new FakeTimeProvider();
        var clock = new GameClock(time);
        using var cancel = new CancellationTokenSource();
        var sleeping = new Sleeper(() => clock.Sleep(TimeSpan.FromSeconds(10), "EnterWarp", cancel.Token));
        WaitingOn(clock, sleeping);
        cancel.Cancel();
        Assert.True(sleeping.Done(5000));
        Assert.IsAssignableFrom<OperationCanceledException>(sleeping.Thrown);
        Assert.Null(clock.WaitOn(sleeping.Id));
    }

    [Fact]
    public void A_cancelled_sleep_on_the_system_clock_throws()
    {
        var clock = new GameClock();
        using var cancel = new CancellationTokenSource();
        // (Cancelled from a thread of its own, not a timer: a timer's callback runs on the thread pool, which a loaded
        // test host can hold up for seconds, and the clock's wait is what is pinned here, not the pool's.)
        using var soon = new ManualResetEventSlim();
        var canceller = new Thread(() =>
        {
            soon.Wait(TimeSpan.FromMilliseconds(50));
            cancel.Cancel();
        }) { IsBackground = true };
        var watch = Stopwatch.StartNew();
        canceller.Start();
        Assert.ThrowsAny<OperationCanceledException>(() => clock.Sleep(TimeSpan.FromSeconds(10), "EnterWarp", cancel.Token));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"{watch.Elapsed.TotalMilliseconds} ms");
        canceller.Join();
    }

    [Fact]
    public void On_the_system_clock_a_sleep_is_thread_sleeps_wait()
    {
        var clock = new GameClock();
        Assert.Same(TimeProvider.System, clock.Time);
        var watch = Stopwatch.StartNew();
        clock.Sleep(TimeSpan.FromMilliseconds(40), "Settle");
        Assert.True(watch.Elapsed >= TimeSpan.FromMilliseconds(35), $"{watch.Elapsed.TotalMilliseconds} ms");
        clock.Sleep(TimeSpan.Zero, "TimedTeleport");
    }

    [Fact]
    public void A_negative_wait_throws_as_thread_sleep_does()
    {
        // (Bot.TimedTeleport sleeps "ready - DateTime.UtcNow": the clock keeps Thread.Sleep's answer to a negative one.)
        Assert.Throws<ArgumentOutOfRangeException>(() => new GameClock().Sleep(TimeSpan.FromMilliseconds(-5), "TimedTeleport"));
        Assert.Throws<ArgumentOutOfRangeException>(() => new GameClock(new FakeTimeProvider()).Sleep(TimeSpan.FromMilliseconds(-5), "TimedTeleport"));
        Assert.Throws<ArgumentOutOfRangeException>(() => new GameClock().Sleep(TimeSpan.FromMilliseconds(-5), "TimedTeleport", new CancellationTokenSource().Token));
    }

    [Fact]
    public async Task A_delay_waits_on_the_clocks_time()
    {
        var time = new FakeTimeProvider();
        var log = new ListLogger();
        var clock = new GameClock(time, log);
        var delay = clock.DelayAsync(TimeSpan.FromMilliseconds(250), "Cinematics").AsTask();
        Assert.False(delay.IsCompleted);
        time.Advance(TimeSpan.FromMilliseconds(250));
        await delay.WaitAsync(TimeSpan.FromSeconds(60));
        Assert.Equal([(LogLevel.Debug, "Idle: a wait of 250 ms in Cinematics.")], log.Lines);
    }

    [Fact]
    public async Task Until_is_true_once_the_condition_holds_and_slow_when_that_took_over_200_ms()
    {
        var time = new FakeTimeProvider();
        var log = new ListLogger();
        var clock = new GameClock(time, log);
        var start = time.GetUtcNow();
        var until = clock.UntilAsync(() => time.GetUtcNow() - start >= TimeSpan.FromMilliseconds(300), TimeSpan.FromSeconds(2),
            "the waypoint menu").AsTask();
        for (var i = 0; i < 40 && !until.IsCompleted; i++)
        {
            time.Advance(clock.PollInterval);
            await Task.Yield();
            await Task.Delay(TimeSpan.FromMilliseconds(1), TimeProvider.System);
        }

        Assert.True(await until.WaitAsync(TimeSpan.FromSeconds(60)));
        Assert.Single(log.Lines, l => l.Level == LogLevel.Information
            && l.Message.StartsWith("Slow: waiting for the waypoint menu took ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Until_met_at_once_is_true_and_quiet()
    {
        var log = new ListLogger();
        var clock = new GameClock(new FakeTimeProvider(), log);
        Assert.True(await clock.UntilAsync(() => true, TimeSpan.FromSeconds(1), "nothing"));
        Assert.Empty(log.Lines);
    }

    [Fact]
    public async Task Until_gives_up_at_its_timeout()
    {
        var time = new FakeTimeProvider { AutoAdvanceAmount = TimeSpan.FromMilliseconds(5) };
        var log = new ListLogger();
        var clock = new GameClock(time, log);
        var until = clock.UntilAsync(() => false, TimeSpan.FromMilliseconds(300), "Akara's menu").AsTask();
        for (var i = 0; i < 300 && !until.IsCompleted; i++)
        {
            time.Advance(clock.PollInterval);
            await Task.Delay(TimeSpan.FromMilliseconds(1), TimeProvider.System);
        }

        Assert.False(await until.WaitAsync(TimeSpan.FromSeconds(60)));
        Assert.Single(log.Lines, l => l.Message.StartsWith("Slow: waiting for Akara's menu gave up after ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_cap_below_the_slow_threshold_is_a_pace_and_its_end_not_told()
    {
        var time = new FakeTimeProvider { AutoAdvanceAmount = TimeSpan.FromMilliseconds(5) };
        var log = new ListLogger();
        var clock = new GameClock(time, log);
        var until = clock.UntilAsync(() => false, TimeSpan.FromMilliseconds(50), "BossRounds.LetThemCome").AsTask();
        for (var i = 0; i < 100 && !until.IsCompleted; i++)
        {
            time.Advance(clock.PollInterval);
            await Task.Delay(TimeSpan.FromMilliseconds(1), TimeProvider.System);
        }

        Assert.False(await until.WaitAsync(TimeSpan.FromSeconds(60)));
        Assert.DoesNotContain(log.Lines, l => l.Message.Contains("gave up", StringComparison.Ordinal));
    }

    [Fact]
    public void The_idle_stretches_are_added_up_by_what_was_waited_for_every_ten_minutes()
    {
        var totals = new IdleTotals();
        var at = new DateTime(2026, 12, 14, 12, 0, 0, DateTimeKind.Utc);
        for (var i = 0; i < 20; i++)
            totals.Add("PickUpNearby", TimeSpan.FromSeconds(2), at.AddSeconds(2 + i));
        totals.Add("a load", TimeSpan.FromSeconds(10), at.AddMinutes(5));
        Assert.Null(totals.Line(at.AddMinutes(9.9)));
        Assert.Equal("Idle 50 s of the last 10 min: PickUpNearby 40 s (x20), a load 10 s (x1).", totals.Line(at.AddMinutes(10)));
        Assert.Null(totals.Line(at.AddMinutes(30)));
        Assert.Equal("no wait seen", IdleMonitor.MostWaitedFor([]));
    }

    [Fact]
    public void The_idle_log_names_the_waits_counted_by_reason_and_length()
    {
        var at = DateTimeOffset.UnixEpoch;
        Assert.Equal("", IdleMonitor.IdleWaits(Array.Empty<ClockWait>()));
        Assert.Equal(" (waits: TalkTo, 50 ms x3; Shop.ChooseOption, 300 ms)", IdleMonitor.IdleWaits(new ClockWait[]
        {
            new ClockWait("Shop.ChooseOption", TimeSpan.FromMilliseconds(300), at),
            new ClockWait("TalkTo", TimeSpan.FromMilliseconds(50), at),
            new ClockWait("TalkTo", TimeSpan.FromMilliseconds(50), at),
            new ClockWait("TalkTo", TimeSpan.FromMilliseconds(50), at),
        }));
        Assert.Equal(" (waits: A, 1 ms; B, 1 ms; C, 1 ms; 1 more)", IdleMonitor.IdleWaits(
            new[] { "A", "B", "C", "D" }.Select(w => new ClockWait(w, TimeSpan.FromMilliseconds(1), at)).ToList()));
    }

    [Fact]
    public async Task The_flow_is_told_in_the_clocks_wait_it_is_in_or_in_none_since_the_last()
    {
        // (For the watchdog's line on a hang: 09:06, 17 December 2026, the flow gave no beat for over ten minutes.)
        var time = new FakeTimeProvider(DateTimeOffset.UnixEpoch);
        var clock = new GameClock(time);
        Assert.Equal("no wait of the flow yet", clock.FlowNow);
        using var flow = clock.BeatOn(new NoBeat());
        var waiting = clock.DelayAsync(TimeSpan.FromSeconds(1), "Shop.ChooseOption");
        time.Advance(TimeSpan.FromMilliseconds(400));
        Assert.Equal("in the clock's wait Shop.ChooseOption for 0 s", clock.FlowNow);
        time.Advance(TimeSpan.FromSeconds(1));
        await waiting;
        Assert.Equal("in none of the clock's waits since Shop.ChooseOption ended", clock.FlowNow);
    }

    private sealed class NoBeat : IHeartbeat
    {
        public void Beat() { }

        public DateTimeOffset LastBeat => DateTimeOffset.UnixEpoch;
    }

    [Fact]
    public void The_idle_log_names_the_three_steps_most_of_a_stretch_went_in()
    {
        // (run2943: "stopped opening Lysander's dialog / then walking to Fara" over 8 s that were the trade at Lysander's.)
        var times = new Dictionary<string, double> { ["opening Lysander's dialog, attempt 1"] = 1300, ["buying potions"] = 6150, ["walking to Fara"] = 400 };
        Assert.Equal(" Most of it in: buying potions (6150 ms), opening Lysander's dialog, attempt 1 (1300 ms), walking to Fara (400 ms).", IdleMonitor.MostOfIt(times, 3));
        Assert.Equal("", IdleMonitor.MostOfIt(new Dictionary<string, double> { ["buying potions"] = 600 }, 1));
    }

    [Fact]
    public async Task AddD2Automation_shares_one_clock()
    {
        await using var provider = new ServiceCollection().AddD2Automation().AddCharacterProfiles().BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
        Assert.Same(provider.GetRequiredService<GameClock>(), provider.GetRequiredService<IGameClock>());
        Assert.Same(TimeProvider.System, provider.GetRequiredService<GameClock>().Time);

        await using var plain = new ServiceCollection().AddD2Automation().BuildServiceProvider();
        var clock = plain.GetRequiredService<IGameClock>();
        Assert.Same(plain.GetRequiredService<GameClock>(), clock);
        Assert.Same(plain.GetRequiredService<TimeProvider>(), clock.Time);
    }
}
