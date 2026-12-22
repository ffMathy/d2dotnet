using D2Dotnet.Automation.Tests.Diagnostics;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Tests.Movement;
using D2Dotnet.Automation.Tests.Navigation;
using D2Dotnet.Automation.Tests.Session;
using D2Dotnet.Automation.World;
using Microsoft.Extensions.Time.Testing;

namespace D2Dotnet.Automation.Tests.World;

/// <summary>Whether something holds the bot up, and the wait in town until nothing does.</summary>
public sealed class HeldUpWatchTests
{
    private static TimeSpan Ms(int milliseconds) => TimeSpan.FromMilliseconds(milliseconds);

    [Fact]
    public void The_time_lost_in_the_last_seconds_counts_once_for_all_threads_and_passes()
    {
        var time = new FakeTimeProvider();
        var watch = new HeldUpWatch(time);
        // (The system's timer a little late, and long waits that took what was asked: nothing.)
        for (var i = 0; i < 100; i++)
            watch.Waited(Ms(50), Ms(90));
        watch.Waited(Ms(5000), Ms(5010));
        Assert.Equal(TimeSpan.Zero, watch.Lately);

        watch.Waited(Ms(50), Ms(550));
        watch.Waited(Ms(100), Ms(500)); // the same moment, another thread
        Assert.Equal(Ms(500), watch.Lately);
        Assert.False(watch.IsHeldUp);
        time.Advance(Ms(1000));
        watch.Waited(Ms(10), Ms(610));
        Assert.Equal(Ms(1100), watch.Lately);
        Assert.True(watch.IsHeldUp);

        time.Advance(Ms(4200));
        Assert.False(watch.IsHeldUp);
        time.Advance(Ms(5000));
        Assert.Equal(TimeSpan.Zero, watch.Lately);
    }

    [Theory]
    [InlineData(AreaId.LutGholein, AreaId.TalRashasTomb1, true)]
    [InlineData(AreaId.LutGholein, AreaId.KurastDocks, false)]
    [InlineData(AreaId.TalRashasTomb1, AreaId.LutGholein, false)]
    public async Task Held_up_the_character_waits_in_town_before_the_character_goes_out(AreaId here, AreaId to, bool waits)
    {
        var clock = new FakeClock();
        var watch = new HeldUpWatch(clock.Time);
        watch.Waited(Ms(50), Ms(2050));
        var reporter = new TellingReporter();
        var leg = new HeldUpLeg(watch, clock, reporter);
        var traveler = new Traveler(new MoveWorld().Heart, new FakeNavigation(), []) { Reporter = reporter };
        var since = clock.Time.GetUtcNow();
        Assert.False(await leg.TryTravelAsync(new TravelState(traveler, to, true, here, default, 1)));
        Assert.Equal(waits, clock.Time.GetUtcNow() - since > Ms(3000));
        Assert.Equal(waits, reporter.Told.Any(s => s.Contains("the computer is too busy", StringComparison.Ordinal)));
    }
}
