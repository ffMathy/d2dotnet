using D2Dotnet.Automation.Survival;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Survival;

// (2026-12-16: picking up gold and opening chests, monsters took her dangerously low: the chores looked at the monsters only
// before each item.)
public sealed class PerilWatchTests
{
    private static readonly DateTime Start = new(2026, 12, 16, 18, 0, 0, DateTimeKind.Utc);

    private static MainPlayer Her(int life, int max = 1000) => new() { Stats = new StatList([new Stat(StatId.Life, life), new Stat(StatId.MaxLife, max)]) };

    [Fact]
    public void A_chore_is_broken_off_when_her_life_falls_a_tenth_within_a_second()
    {
        // (The history keeps her life in percent, as the survival check reads it.)
        var vitals = new VitalsHistory();
        var watch = new PerilWatch(vitals);
        vitals.Add(Start, 100);
        Assert.Null(watch.Why(Her(950), Start.AddMilliseconds(500), null));
        Assert.Contains("fell by 12%", watch.Why(Her(880), Start.AddMilliseconds(800), null));
    }

    [Fact]
    public void Little_life_at_full_health_is_no_fall()
    {
        // (A Warlock of 59 life at full health read as falling by 35: every pick-up was broken off, run3608.)
        var vitals = new VitalsHistory();
        vitals.Add(Start, 100);
        Assert.Null(new PerilWatch(vitals).Why(Her(59, max: 59), Start.AddMilliseconds(500), null));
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
