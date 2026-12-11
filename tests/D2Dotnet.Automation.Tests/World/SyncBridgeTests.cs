using D2Dotnet.Automation.World;

namespace D2Dotnet.Automation.Tests.World;

/// <summary>
/// <see cref="SyncBridge"/> (stage 60 of docs/architecture.md): the one sync-over-async, which gives the task's result,
/// throws its own exception (an interrupt reaches the caller as it is, not wrapped), and sets a caller's
/// synchronization context aside so an await inside cannot wait for the blocked thread.
/// </summary>
public sealed class SyncBridgeTests
{
    [Fact]
    public void Run_GivesTheResult()
    {
        var clock = new GameClock();
        Assert.Equal(42, SyncBridge.Run(async () =>
        {
            await clock.DelayAsync(TimeSpan.FromMilliseconds(5), "Test");
            return 42;
        }));
    }

    [Fact]
    public void Run_ThrowsTheTasksOwnException()
    {
        var clock = new GameClock();
        var stop = Assert.Throws<AutomationStoppedException>(() => SyncBridge.Run(async () =>
        {
            await clock.DelayAsync(TimeSpan.FromMilliseconds(5), "Test");
            throw new AutomationStoppedException("End pressed.");
        }));
        Assert.Equal("End pressed.", stop.Message);
    }

    // A context that never runs what is posted to it: an await resuming on it would wait for ever.
    private sealed class NeverRuns : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state)
        {
        }
    }

    [Fact]
    public void Run_SetsTheCallersContextAside_AndGivesItBack()
    {
        var clock = new GameClock();
        var context = new NeverRuns();
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(context);
        try
        {
            SyncBridge.Run(async () =>
            {
                await Task.Yield();
                await clock.DelayAsync(TimeSpan.FromMilliseconds(5), "Test");
            });
            Assert.Same(context, SynchronizationContext.Current);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }
}
