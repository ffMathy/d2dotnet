using D2Dotnet.Automation.Survival;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Survival;

// (2026-12-16: picking up gold and opening chests, monsters took her dangerously low: the chores looked at the monsters only
// before each item.)
public sealed class PerilWatchTests
{
    private static readonly DateTime Start = new(2026, 12, 16, 18, 0, 0, DateTimeKind.Utc);

    private static MainPlayer Her(int life) => new() { Stats = new StatList([new Stat(StatId.Life, life), new Stat(StatId.MaxLife, 1000)]) };

    [Fact]
    public void A_chore_is_broken_off_when_her_life_falls_a_tenth_within_a_second()
    {
        var vitals = new VitalsHistory();
        var watch = new PerilWatch(vitals);
        using var scope = watch.Begin("picking up the Gold", null, CancellationToken.None);
        vitals.Add(Start, 1000);
        watch.Beat(Her(950), Start.AddMilliseconds(500));
        Assert.False(scope.Token.IsCancellationRequested);
        watch.Beat(Her(880), Start.AddMilliseconds(800));
        Assert.True(scope.Token.IsCancellationRequested);
        Assert.Contains("fell by 120", scope.Tripped);
    }

    [Fact]
    public void A_chore_is_broken_off_when_its_threat_comes_near_and_one_ended_is_no_longer_watched()
    {
        var watch = new PerilWatch(new VitalsHistory());
        var near = false;
        var ended = watch.Begin("opening the chest", () => true, CancellationToken.None);
        ended.Dispose();
        using var scope = watch.Begin("opening the chest", () => near, CancellationToken.None);
        watch.Beat(Her(1000), Start);
        Assert.False(scope.Token.IsCancellationRequested);
        near = true;
        watch.Beat(Her(1000), Start.AddMilliseconds(50));
        Assert.Equal("monsters that are a danger came near", scope.Tripped);
    }
}
