using System.Collections.Concurrent;
using D2Dotnet.Automation.World;

namespace D2Dotnet.Automation.Tests.World;

/// <summary>
/// The safe point of the flow (stage 60 of the architecture's migration): an awaited wait made after an <c>await</c> resumed on
/// a pool thread still beats the heartbeat given to the thread that began the flow (the bot's, blocked until its flow
/// ends, as the main thread is under an async Main since stage 64), and is shown as that thread's wait; a thread, timer or pool work started off the flow
/// (<see cref="DetachedStart"/>), or after the scope ended, never beats it.
/// </summary>
[Collection(nameof(RealTimeTests))]
public sealed class FlowSafePointTests
{
    // A heartbeat counting its beats and the threads they ran on.
    private sealed class ThreadsHeartbeat : IHeartbeat
    {
        private int _beats;
        private long _lastBeatTicks = DateTimeOffset.MinValue.UtcTicks;

        public int Beats => Volatile.Read(ref _beats);

        public ConcurrentBag<int> Threads { get; } = [];

        public DateTimeOffset LastBeat => new(Interlocked.Read(ref _lastBeatTicks), TimeSpan.Zero);

        public void Beat()
        {
            Interlocked.Increment(ref _beats);
            Threads.Add(Environment.CurrentManagedThreadId);
            Interlocked.Exchange(ref _lastBeatTicks, DateTimeOffset.UtcNow.UtcTicks);
        }
    }

    private static GameClock BeatingClock(int everyMs) =>
        new(TimeProvider.System, options: new ClockOptions { BeatOnWait = true, BeatEvery = TimeSpan.FromMilliseconds(everyMs) });

    // The thread that began the flow blocked until the flow ends, as the main thread is under an async Main (stage 64: what
    // the SyncBridge of stages 60 to 63 did, gone with it).
    private static void BlockOn(Func<Task> flow) => flow().GetAwaiter().GetResult();

    // Runs body on a thread of its own (the bot's: no synchronization context), as the bot runs; its exception rethrown.
    private static void OnBotThread(Action body)
    {
        Exception? failed = null;
        var thread = new Thread(() =>
        {
            try
            {
                body();
            }
            catch (Exception e)
            {
                failed = e;
            }
        }) { IsBackground = true, Name = "Bot" };
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(60)), "The bot's thread did not end.");
        if (failed is not null)
            throw new InvalidOperationException("The bot's thread failed.", failed);
    }

    [Fact]
    public void AWaitAwaitedTwice_StillBeats_AfterResumingOnAPoolThread()
    {
        var clock = BeatingClock(everyMs: 10); // (Long waits for it: with 40 ms, one late timer on a busy machine left no beat in them.)
        var heartbeat = new ThreadsHeartbeat();
        int bot = 0, secondOn = 0, afterFirst = 0, afterSecond = 0;
        OnBotThread(() =>
        {
            bot = Environment.CurrentManagedThreadId;
            using var scope = clock.BeatOn(heartbeat);
            BlockOn(async () =>
            {
                await clock.DelayAsync(TimeSpan.FromMilliseconds(400), "First");
                afterFirst = heartbeat.Beats;
                // (The bot's thread is blocked until the flow ends: the flow went on on a pool thread.)
                secondOn = Environment.CurrentManagedThreadId;
                await clock.DelayAsync(TimeSpan.FromMilliseconds(400), "Second");
                afterSecond = heartbeat.Beats;
            });
        });

        Assert.NotEqual(bot, secondOn);
        Assert.True(afterFirst > 0, "the first wait did not beat");
        Assert.True(afterSecond > afterFirst, $"the second wait, on a pool thread, did not beat ({afterFirst} then {afterSecond})");
        Assert.Contains(heartbeat.Threads, thread => thread != bot);
    }

    [Fact]
    public void AnAwaitedWaitOnAPoolThread_IsShownAsTheBotThreadsWait()
    {
        var clock = BeatingClock(everyMs: 10);
        var heartbeat = new ThreadsHeartbeat();
        var bot = 0;
        ClockWait? seen = null;
        using var second = new ManualResetEventSlim();
        var watcher = new Thread(() =>
        {
            second.Wait(TimeSpan.FromSeconds(60));
            // (Looked at for as long as the second wait lasts, not a count of yields: 200 yields ended before it began on a
            // busy Linux runner, CI 21 December 2026.)
            var looking = System.Diagnostics.Stopwatch.StartNew();
            while (looking.Elapsed < TimeSpan.FromSeconds(5) && seen is not { Why: "Second" })
            {
                seen = clock.WaitOn(Volatile.Read(ref bot));
                Thread.Yield();
            }
        }) { IsBackground = true };
        watcher.Start();
        OnBotThread(() =>
        {
            Volatile.Write(ref bot, Environment.CurrentManagedThreadId);
            using var scope = clock.BeatOn(heartbeat);
            BlockOn(async () =>
            {
                await clock.DelayAsync(TimeSpan.FromMilliseconds(20), "First");
                second.Set();
                await clock.DelayAsync(TimeSpan.FromMilliseconds(300), "Second");
            });
        });
        watcher.Join(TimeSpan.FromSeconds(60));

        Assert.Equal("Second", seen?.Why);
        Assert.Null(clock.WaitOn(bot));
    }

    [Fact]
    public void PoolWorkStartedOffTheFlow_NeverBeats()
    {
        var clock = BeatingClock(everyMs: 1);
        var heartbeat = new ThreadsHeartbeat();
        OnBotThread(() =>
        {
            using var scope = clock.BeatOn(heartbeat);
            var work = DetachedStart.Run(() => Task.Run(() => clock.Sleep(TimeSpan.FromMilliseconds(30), "Probe")));
            work.Wait();
            using var fired = new ManualResetEventSlim();
            using var timer = DetachedStart.Run(() => new Timer(_ =>
            {
                clock.Sleep(TimeSpan.FromMilliseconds(5), "Trail");
                fired.Set();
            }, null, 10, Timeout.Infinite));
            Assert.True(fired.Wait(TimeSpan.FromSeconds(60)));
        });

        Assert.Equal(0, heartbeat.Beats);
    }

    /// <summary>
    /// The thread that began the flow ends while the flow goes on (under an async Main it is a pool thread). The threads
    /// started after it, one of which would be given its id, neither beat its heartbeat nor show their waits as its.
    /// (The hover writer was given it: it beat the bot's heartbeat, and hid what the bot waited for.)
    /// </summary>
    [Fact]
    public void AThreadStartedAfterTheBotsEnded_NeverTakesItsSafePoint()
    {
        var clock = BeatingClock(everyMs: 1);
        var heartbeat = new ThreadsHeartbeat();
        var bot = 0;
        IDisposable? scope = null;
        OnBotThread(() => (bot, scope) = (Environment.CurrentManagedThreadId, clock.BeatOn(heartbeat)));

        var shown = 0;
        for (var round = 0; round < 20; round++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers(); // (an ended thread's id is free once the thread is collected)
            var threads = Enumerable.Range(0, 8).Select(_ => new Thread(() =>
            {
                clock.Sleep(TimeSpan.FromMilliseconds(5), "Other");
            })).ToList();
            threads.ForEach(t => t.Start());
            while (threads.Any(t => t.IsAlive))
                if (clock.WaitOn(bot) is not null)
                    shown++;
        }

        Assert.Equal(0, heartbeat.Beats);
        Assert.Equal(0, shown);
        scope!.Dispose();
    }

    [Fact]
    public void TheFlowsSafePoint_EndsWithItsScope()
    {
        var clock = BeatingClock(everyMs: 1);
        var heartbeat = new ThreadsHeartbeat();
        Task? later = null;
        using var go = new ManualResetEventSlim();
        OnBotThread(() =>
        {
            using (clock.BeatOn(heartbeat))
                // (Begun inside the scope, with the flow: it waits only once the scope has ended.)
                later = Task.Run(() =>
                {
                    go.Wait();
                    clock.Sleep(TimeSpan.FromMilliseconds(20), "Late");
                });
            go.Set();
            later.Wait();
        });

        Assert.Equal(0, heartbeat.Beats);
    }
}
