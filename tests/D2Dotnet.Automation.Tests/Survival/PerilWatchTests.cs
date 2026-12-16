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
        vitals.Add(Start, 1000);
        Assert.Null(watch.Why(Her(950), Start.AddMilliseconds(500), null));
        Assert.Contains("fell by 120", watch.Why(Her(880), Start.AddMilliseconds(800), null));
    }

    [Fact]
    public void A_chore_is_broken_off_when_its_threat_comes_near_and_it_stays_broken_off()
    {
        var watch = new PerilWatch(new VitalsHistory());
        var (near, now) = (false, Start);
        var breakOff = watch.BreakOff(() => Her(1000), () => now, () => near);
        Assert.Null(breakOff());
        (near, now) = (true, Start.AddMilliseconds(50));
        Assert.Equal("monsters that are a danger came near", breakOff());
        // (The walk ended on it: the chore still stops at its next mark, though the monster stepped back.)
        near = false;
        Assert.Equal("monsters that are a danger came near", breakOff());
    }
}
