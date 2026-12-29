using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.Tests.Movement;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Survival;

// (2026-12-16: picking up gold and opening chests, monsters took them dangerously low: the chores looked at the monsters only
// before each item.)
public sealed class PerilWatchTests
{
    private static readonly DateTime Start = new(2026, 12, 16, 18, 0, 0, DateTimeKind.Utc);

    private static MainPlayer Character(int life, int max = 1000) => new() { Stats = new StatList([new Stat(StatId.Life, life), new Stat(StatId.MaxLife, max)]) };

    [Fact]
    public void A_chore_is_broken_off_when_their_life_falls_a_tenth_within_a_second()
    {
        // (The history keeps their life in percent, as the survival check reads it.)
        var vitals = new VitalsHistory();
        var watch = new PerilWatch(vitals);
        vitals.Add(Start, 100);
        Assert.Null(watch.Why(Character(950), Start.AddMilliseconds(500), null));
        Assert.Contains("fell by 12%", watch.Why(Character(880), Start.AddMilliseconds(800), null));
    }

    // (A second chest opened a second after the first was broken off: run4431 13:40:57-13:41:01, 29 December 2026.)
    [Theory]
    [InlineData(870, 1, 15, true)]
    [InlineData(950, 1, 15, false)] // a scratch
    [InlineData(870, 5, 15, false)] // held for four seconds
    [InlineData(870, 1, 40, false)] // nobody near who shoots
    public void No_chore_is_begun_right_after_such_a_fall_with_monsters_about(int life, int seconds, int off, bool struck)
    {
        var world = new MoveWorld { Enemy = false };
        world.More.Add(new Monster { Id = new UnitId(20), Class = MonsterId.Zombie, Position = new Point(100 + off, 100), Stats = new StatList([new Stat(StatId.Life, Monster.FullLife)]) });
        var vitals = new VitalsHistory();
        vitals.Add(Start, 100);
        vitals.Add(Start.AddMilliseconds(500), life / 10);
        Assert.Equal(struck, new PerilWatch(vitals).StruckOfLate(Character(life) with { Position = new Point(100, 100) }, Start.AddSeconds(seconds), world.Queries(true)));
    }

    [Fact]
    public void Little_life_at_full_health_is_no_fall()
    {
        // (A Warlock of 59 life at full health read as falling by 35: every pick-up was broken off, run3608.)
        var vitals = new VitalsHistory();
        vitals.Add(Start, 100);
        Assert.Null(new PerilWatch(vitals).Why(Character(59, max: 59), Start.AddMilliseconds(500), null));
    }

    [Fact]
    public void A_chore_is_broken_off_when_its_threat_comes_near_and_it_stays_broken_off()
    {
        var watch = new PerilWatch(new VitalsHistory());
        var (near, now) = (false, Start);
        var breakOff = watch.BreakOff(() => Character(1000), () => now, () => near);
        Assert.Null(breakOff());
        (near, now) = (true, Start.AddMilliseconds(50));
        Assert.Equal("monsters that are a danger came near", breakOff());
        // (The walk ended on it: the chore still stops at its next mark, though the monster stepped back.)
        near = false;
        Assert.Equal("monsters that are a danger came near", breakOff());
    }
}
