using System.Diagnostics;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.World;
using D2Dotnet.Extensions.DependencyInjection;
using D2Dotnet.Game;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace D2Dotnet.Automation.Tests.World;

/// <summary>
/// The heartbeat at clock waits of stage 23 of docs/architecture.md: with <see cref="ClockOptions.BeatOnWait"/> a wait
/// on a thread given a heartbeat beats it (after the wait, and every <see cref="ClockOptions.BeatEvery"/> within a
/// longer one, never more often, never inside a beat, never on another thread), a guard's exception ends the wait;
/// <see cref="WaitHeartbeat"/> beats the bot's heartbeat on one read, checks only the stop key out of a game and while
/// a death is being handled; <see cref="HeartbeatGapMonitor"/> gives the watchdog's line for a gap over 500 ms in play.
/// </summary>
public sealed partial class HeartbeatTests
{
    // A heartbeat counting its beats (from any thread), with what a beat does.
    private sealed class CountingHeartbeat(TimeProvider? time = null) : IHeartbeat
    {
        private int _beats;
        private long _lastBeatTicks = DateTimeOffset.MinValue.UtcTicks;

        public int Beats => Volatile.Read(ref _beats);

        public Action? OnBeat { get; set; }

        public DateTimeOffset LastBeat
        {
            get => new(Interlocked.Read(ref _lastBeatTicks), TimeSpan.Zero);
            set => Interlocked.Exchange(ref _lastBeatTicks, value.UtcTicks);
        }

        public void Beat()
        {
            Interlocked.Increment(ref _beats);
            LastBeat = (time ?? TimeProvider.System).GetUtcNow();
            OnBeat?.Invoke();
        }
    }

    private static GameClock BeatingClock(int everyMs) =>
        new(TimeProvider.System, options: new ClockOptions { BeatOnWait = true, BeatEvery = TimeSpan.FromMilliseconds(everyMs) });

    [Fact]
    public void ClockWaits_DoNotBeat_WhenBeatOnWaitIsOff()
    {
        var clock = new GameClock(TimeProvider.System);
        Assert.False(clock.Options.BeatOnWait);
        var heartbeat = new CountingHeartbeat();
        using (clock.BeatOn(heartbeat))
        {
            clock.Sleep(TimeSpan.FromMilliseconds(60), "Test");
            clock.Sleep(TimeSpan.FromMilliseconds(5), "Test");
        }

        Assert.Equal(0, heartbeat.Beats);
    }

    [Fact]
    public void ClockWait_BeatsAfterTheWait_AtMostOnceABeatEvery()
    {
        var clock = BeatingClock(everyMs: 500);
        var heartbeat = new CountingHeartbeat();
        using var scope = clock.BeatOn(heartbeat);
        Assert.Same(heartbeat, clock.HeartbeatOn(Environment.CurrentManagedThreadId));

        clock.Sleep(TimeSpan.FromMilliseconds(5), "Test");
        Assert.Equal(1, heartbeat.Beats);
        clock.Sleep(TimeSpan.FromMilliseconds(5), "Test"); // a beat a moment ago: none
        Assert.Equal(1, heartbeat.Beats);

        // (The heartbeat's own last beat counts: a read of the player just now is a beat.)
        var other = new CountingHeartbeat { LastBeat = DateTimeOffset.UtcNow };
        using (clock.BeatOn(other))
            clock.Sleep(TimeSpan.FromMilliseconds(5), "Test");
        Assert.Equal(0, other.Beats);
    }

    [Fact]
    public async Task LongClockWait_BeatsWithin_AndLastsWhatWasAsked()
    {
        // (On the clock's own time, as Delay_BeatsToo: in real time a loaded test host can sleep one 20 ms slice for most
        // of the wait, and the beats within it are not there to count.)
        var time = new TimerCountingTime();
        var clock = new GameClock(time, options: new ClockOptions { BeatOnWait = true, BeatEvery = TimeSpan.FromMilliseconds(20) });
        var heartbeat = new CountingHeartbeat(time);
        var started = time.GetTimestamp();
        // (The safe point is the waiting thread's: the wait runs on its own thread while the time is moved on here.)
        var sleep = Task.Factory.StartNew(() =>
        {
            using var scope = clock.BeatOn(heartbeat);
            clock.Sleep(TimeSpan.FromMilliseconds(300), "Test");
            Assert.Null(clock.WaitOn(Environment.CurrentManagedThreadId));
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        await Drive(time, sleep);

        Assert.Equal(TimeSpan.FromMilliseconds(300), time.GetElapsedTime(started));
        // A beat after each 20 ms slice of the wait.
        Assert.Equal(15, heartbeat.Beats);
    }

    [Fact]
    public void AGuardsException_EndsTheWaitThere()
    {
        var clock = BeatingClock(everyMs: 20);
        var heartbeat = new CountingHeartbeat();
        var took = Stopwatch.StartNew();
        heartbeat.OnBeat = () =>
        {
            if (took.ElapsedMilliseconds > 100)
                throw new AutomationStoppedException("End pressed.");
        };
        using var scope = clock.BeatOn(heartbeat);

        var stop = Assert.Throws<AutomationStoppedException>(() => clock.Sleep(TimeSpan.FromSeconds(10), "Test"));
        Assert.Equal("End pressed.", stop.Message);
        Assert.InRange(took.ElapsedMilliseconds, 100, 3000);
        Assert.Null(clock.WaitOn(Environment.CurrentManagedThreadId));

        // An infinite wait too.
        took.Restart();
        Assert.Throws<AutomationStoppedException>(() => clock.Sleep(Timeout.InfiniteTimeSpan, "Test"));
    }

    [Fact]
    public async Task WaitsOnAnotherThread_NeverBeat()
    {
        var clock = BeatingClock(everyMs: 1);
        var heartbeat = new CountingHeartbeat();
        using var scope = clock.BeatOn(heartbeat);
        var thread = Environment.CurrentManagedThreadId;
        await Task.Factory.StartNew(() =>
        {
            Assert.NotEqual(thread, Environment.CurrentManagedThreadId);
            clock.Sleep(TimeSpan.FromMilliseconds(30), "Test");
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

        Assert.Equal(0, heartbeat.Beats);
    }

    [Fact]
    public void TheScope_GivesTheOuterHeartbeatBack_AndEndsTheBeats()
    {
        var clock = BeatingClock(everyMs: 50);
        var outer = new CountingHeartbeat();
        var inner = new CountingHeartbeat();
        var thread = Environment.CurrentManagedThreadId;
        using (clock.BeatOn(outer))
        {
            using (clock.BeatOn(inner))
            {
                clock.Sleep(TimeSpan.FromMilliseconds(5), "Test");
                Assert.Same(inner, clock.HeartbeatOn(thread));
            }

            Assert.Same(outer, clock.HeartbeatOn(thread));
            clock.Sleep(TimeSpan.FromMilliseconds(5), "Test");
        }

        Assert.Null(clock.HeartbeatOn(thread));
        clock.Sleep(TimeSpan.FromMilliseconds(5), "Test");
        Assert.Equal(1, inner.Beats);
        Assert.Equal(1, outer.Beats);
    }

    [Fact]
    public void AWaitInsideABeat_IsNoSafePoint()
    {
        var clock = BeatingClock(everyMs: 50);
        var heartbeat = new CountingHeartbeat();
        heartbeat.OnBeat = () => clock.Sleep(TimeSpan.FromMilliseconds(20), "ProofTrail"); // a guard's screenshot waits
        using var scope = clock.BeatOn(heartbeat);
        clock.Sleep(TimeSpan.FromMilliseconds(5), "Test");
        Assert.Equal(1, heartbeat.Beats);

        // Inside the bot's own beat (Bot.Player()'s), a guard's wait does not beat the clock's heartbeat either (a fresh
        // one, which the wait would beat anywhere else).
        var fresh = new CountingHeartbeat();
        using var inner = clock.BeatOn(fresh);
        var (state, _, _) = NewState(Alive());
        var played = new Heartbeat([new Probe(1, [], _ => clock.Sleep(TimeSpan.FromMilliseconds(20), "Test"))], state);
        played.Beat();
        Assert.Equal(0, fresh.Beats);
        clock.Sleep(TimeSpan.FromMilliseconds(5), "Test");
        Assert.Equal(1, fresh.Beats);
        Assert.False(Heartbeat.BeatingOnThisThread);
    }

    [Fact]
    public async Task Delay_BeatsToo()
    {
        // (On the clock's own time: in real time a loaded test host starves the wait's continuations, which then run
        // once, late, and beat once; what is pinned is the beat at each BeatEvery of the wait's time.)
        var time = new TimerCountingTime();
        var clock = new GameClock(time, options: new ClockOptions { BeatOnWait = true, BeatEvery = TimeSpan.FromMilliseconds(20) });
        var heartbeat = new CountingHeartbeat(time);
        using var scope = clock.BeatOn(heartbeat);
        // (The safe point is the calling thread's, taken as the wait begins: the flow beats it wherever it goes on.)
        var delay = clock.DelayAsync(TimeSpan.FromMilliseconds(150), "Test").AsTask();
        await Drive(time, delay);
        // A beat after each 20 ms slice but the last (10 ms, too soon after the one at 140 ms for the closing beat).
        Assert.Equal(7, heartbeat.Beats);
    }

    [Fact]
    public async Task Until_BeatsToo()
    {
        var time = new TimerCountingTime();
        var clock = new GameClock(time, options: new ClockOptions { BeatOnWait = true, BeatEvery = TimeSpan.FromMilliseconds(20) });
        var heartbeat = new CountingHeartbeat(time);
        using var scope = clock.BeatOn(heartbeat);
        var until = clock.UntilAsync(() => false, TimeSpan.FromMilliseconds(150), "Test").AsTask();
        await Drive(time, until);
        Assert.False(await until);
        // A beat after each 25 ms poll (over BeatEvery apart): at 25, 50, 75, 100, 125 and 150 ms.
        Assert.Equal(6, heartbeat.Beats);
    }

    // A fake clock counting the timers armed on it (each wait slice or poll is one), with the last one's due time.
    // Task.Delay makes its timer unarmed and arms it after (Change): the count is of the arming, so the time is never
    // moved on before the due time is set.
    private sealed class TimerCountingTime : FakeTimeProvider
    {
        private int _armed;
        private long _dueTicks;

        public int Armed => Volatile.Read(ref _armed);

        public TimeSpan Due => TimeSpan.FromTicks(Interlocked.Read(ref _dueTicks));

        private void Arm(TimeSpan dueTime)
        {
            Interlocked.Exchange(ref _dueTicks, dueTime.Ticks);
            Interlocked.Increment(ref _armed);
        }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new CountedTimer(base.CreateTimer(callback, state, dueTime, period), this);
            if (dueTime != Timeout.InfiniteTimeSpan)
                Arm(dueTime);
            return timer;
        }

        private sealed class CountedTimer(ITimer timer, TimerCountingTime time) : ITimer
        {
            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                var changed = timer.Change(dueTime, period);
                if (dueTime != Timeout.InfiniteTimeSpan)
                    time.Arm(dueTime);
                return changed;
            }

            public void Dispose() => timer.Dispose();

            public ValueTask DisposeAsync() => timer.DisposeAsync();
        }
    }

    // Moves the fake time on to each timer the wait arms in turn, the next once the wait has gone on from the last:
    // its next timer armed, or the wait over.
    private static async Task Drive(TimerCountingTime time, Task wait)
    {
        var took = Stopwatch.StartNew();
        // (The first timer armed before any is moved on to: armed between the two reads below, its time was moved on twice.)
        while (!wait.IsCompleted && time.Armed == 0)
        {
            Assert.True(took.Elapsed < TimeSpan.FromSeconds(30), "The wait armed no timer.");
            await Task.Yield();
        }

        while (!wait.IsCompleted)
        {
            var armed = time.Armed;
            time.Advance(time.Due);
            var spin = new SpinWait();
            while (!wait.IsCompleted && time.Armed == armed)
            {
                Assert.True(took.Elapsed < TimeSpan.FromSeconds(30), "The wait did not go on after its timer.");
                spin.SpinOnce();
            }
        }

        await wait;
    }

    [Fact]
    public void TheEndKey_StopsALongWait_ThroughTheBotsPieces()
    {
        var clock = BeatingClock(everyMs: 50);
        var (state, _, _) = NewState(Alive());
        var key = new Key();
        var events = new AutomationEventBus();
        var stop = new StopKeyGuard(key);
        var death = new DeathGuard(events);
        var heartbeat = new Heartbeat([stop, death, new AreaArrivalGuard(events)], state);
        using var scope = clock.BeatOn(new WaitHeartbeat(heartbeat, state, death, stop));
        // (Pressed from a thread of its own, not a timer: a timer's callback waits for the thread pool, which a loaded
        // test host can hold up for seconds.)
        using var soon = new ManualResetEventSlim();
        var press = new Thread(() =>
        {
            soon.Wait(TimeSpan.FromMilliseconds(150));
            key.IsPressed = true;
        }) { IsBackground = true };

        var took = Stopwatch.StartNew();
        press.Start();
        var stopped = Assert.Throws<AutomationStoppedException>(() => clock.Sleep(TimeSpan.FromSeconds(10), "TownChores"));
        Assert.Equal("End pressed.", stopped.Message);
        Assert.InRange(took.ElapsedMilliseconds, 140, 3000);
        press.Join();
    }

    [Fact]
    public void WaitHeartbeat_OutOfAGame_ChecksTheStopKeyAlone()
    {
        var (state, source, _) = NewState(player: null);
        var ran = new List<string>();
        var key = new Key();
        var stop = new StopKeyGuard(key);
        var heartbeat = new Heartbeat([stop, new Probe(250, ran)], state);
        var atWaits = new WaitHeartbeat(heartbeat, state, stop: stop);

        atWaits.Beat(); // no "Not in a game any more." from a wait
        Assert.Empty(ran);
        Assert.Equal(DateTimeOffset.MinValue, atWaits.LastBeat);
        key.IsPressed = true;
        Assert.Equal("End pressed.", Assert.Throws<AutomationStoppedException>(atWaits.Beat).Message);

        key.IsPressed = false;
        source.Player = Alive();
        state.Invalidate();
        var reads = source.Reads["MainPlayer"];
        atWaits.Beat();
        Assert.Equal(["guard 250"], ran);
        Assert.Equal(reads + 1, source.Reads["MainPlayer"]); // the guards and the check share one read
        Assert.Equal(heartbeat.LastBeat, atWaits.LastBeat);
        Assert.NotEqual(DateTimeOffset.MinValue, atWaits.LastBeat);
    }

    [Fact]
    public void WaitHeartbeat_DoesNotThrowADeathAgain_WhileItIsHandled()
    {
        var (state, source, _) = NewState(Alive(life: 0));
        var events = new AutomationEventBus();
        var died = 0;
        events.Subscribe<CharacterDied>(_ => died++);
        var death = new DeathGuard(events);
        var heartbeat = new Heartbeat([death], state);
        var atWaits = new WaitHeartbeat(heartbeat, state, death);

        // Noticed first at a wait: thrown from it.
        Assert.False(death.Reported);
        Assert.Throws<CharacterDiedException>(atWaits.Beat);
        Assert.True(death.Reported);
        Assert.Equal(1, died);

        // Being handled (the death screen, the screenshot, the Esc): the waits do not throw it again; a read of the
        // player still does, as before.
        state.Invalidate();
        atWaits.Beat();
        Assert.Equal(1, died);
        state.Invalidate();
        Assert.Throws<CharacterDiedException>(heartbeat.Beat);

        // Alive again: the next death is one again.
        source.Player = Alive(life: 30);
        state.Invalidate();
        atWaits.Beat();
        Assert.False(death.Reported);
        source.Player = Alive(life: 0);
        state.Invalidate();
        Assert.Throws<CharacterDiedException>(atWaits.Beat);
    }

    [Fact]
    public void GapMonitor_LogsAGapOver500Ms_WhenTheNextBeatComes()
    {
        var time = new FakeTimeProvider();
        var heartbeat = new CountingHeartbeat(time);
        var monitor = new HeartbeatGapMonitor(heartbeat, time);
        heartbeat.Beat();

        // Beats every 100 ms: no gap.
        for (var i = 0; i < 10; i++)
        {
            time.Advance(TimeSpan.FromMilliseconds(100));
            heartbeat.Beat();
            Assert.Null(monitor.Observe(inPlay: true, "walking to Akara"));
        }

        // 1.2 s without one: noted once past 500 ms, logged with its length and step when the beat comes.
        time.Advance(TimeSpan.FromMilliseconds(600));
        Assert.Null(monitor.Observe(true, "finding a path to the Tower Cellar"));
        time.Advance(TimeSpan.FromMilliseconds(600));
        Assert.Null(monitor.Observe(true, "something later"));
        heartbeat.Beat();
        Assert.Equal("No heartbeat for 1.2 s in Step \"finding a path to the Tower Cellar\".", monitor.Observe(true, "next"));
        Assert.Null(monitor.Observe(true, "next"));

        // Out of play (a load, no game, dead): no gap, and the time out of play does not start one.
        time.Advance(TimeSpan.FromMilliseconds(600));
        Assert.Null(monitor.Observe(true, "taking the waypoint"));
        Assert.Null(monitor.Observe(false, "loading"));
        time.Advance(TimeSpan.FromSeconds(10));
        heartbeat.Beat();
        Assert.Null(monitor.Observe(true, "arrived"));
        time.Advance(TimeSpan.FromSeconds(10));
        Assert.Null(monitor.Observe(false, "left the game"));
        Assert.Null(monitor.Observe(true, "a new game"));
        time.Advance(TimeSpan.FromMilliseconds(400));
        Assert.Null(monitor.Observe(true, "a new game"));
        heartbeat.Beat();
        Assert.Null(monitor.Observe(true, "a new game"));
    }

    [Fact]
    public void AddD2Automation_ClockLeavesTheBeatOff_AndTakesTheRegisteredOptions()
    {
        using (var plain = new ServiceCollection().AddD2Automation().BuildServiceProvider())
            Assert.False(plain.GetRequiredService<GameClock>().Options.BeatOnWait);

        var on = new ClockOptions { BeatOnWait = true };
        using var provider = new ServiceCollection().AddSingleton(on).AddD2Automation().BuildServiceProvider();
        Assert.Same(on, provider.GetRequiredService<GameClock>().Options);
    }

    [Fact]
    public void TheSampleBotsClock_BeatsAtWaits_AndTheCompositionRootSaysSo()
    {
        using var provider = new ServiceCollection().AddSampleBot().BuildServiceProvider();
        var clock = provider.GetRequiredService<GameClock>();
        Assert.True(clock.Options.BeatOnWait);
        Assert.Equal(TimeSpan.FromMilliseconds(100), clock.Options.BeatEvery);
        Assert.Same(clock.Options, provider.GetRequiredService<ClockOptions>());
    }

    [Fact]
    public void HeartbeatContext_WithAPlayerRead_ReadsNoMore()
    {
        var (state, source, _) = NewState(Alive());
        var player = Alive(x: 7);
        var context = new HeartbeatContext(state, DateTimeOffset.UtcNow, player);
        Assert.Same(player, context.Player);
        Assert.False(source.Reads.ContainsKey("MainPlayer"));
    }
}
