using D2Dotnet.Automation.Survival;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Survival;

/// <summary><see cref="VitalController"/>: what the character loses and needs, read off their life with the potions at work set off against it.</summary>
public sealed class VitalControllerTests
{
    private const double Max = 720;
    private static readonly DateTime T0 = new(2026, 12, 14, 12, 0, 0, DateTimeKind.Utc);

    private static readonly VitalController Life = new(PotionType.Healing, new SurvivalOptions().Life, PotionEffects.BuiltIn);

    private static VitalReading At(double seconds, double points, int? forecast = null) => new(T0.AddSeconds(seconds), points, Max, forecast);

    private static List<VitalReading> Course(double from, double slope, double seconds) =>
        [.. Enumerable.Range(0, (int)Math.Round(seconds * 10) + 1).Select(i => At(i / 10.0, from + slope * i / 10))];

    private static VitalDemand Follow(IReadOnlyList<VitalReading> readings, params PotionDrunk[] drunk) => Life.Follow(readings, drunk, CharacterClass.Sorceress);

    [Fact]
    public void Steady_at_the_level_wanted_nothing_is_needed()
    {
        var demand = Follow(Course(0.75 * Max, 0, 5));
        Assert.Equal((0, 0, 0), (demand.Loss, demand.Burst, demand.Needed));
    }

    [Fact]
    public void A_steady_loss_is_needed_back_and_more_below_the_level_wanted()
    {
        var demand = Follow(Course(700, -40, 4));
        Assert.InRange(demand.Loss, 37, 40);
        Assert.InRange(demand.Needed, 33, 45); // (above its level: what is lost, less what there is to spare)
        var lower = Follow(Course(400, -40, 4));
        Assert.InRange(lower.Needed, 100, 130);
        Assert.InRange(lower.NeededAllAlong, 80, lower.Needed);
    }

    [Fact]
    public void One_low_read_among_many_is_neither_a_loss_nor_a_need_that_stays()
    {
        var readings = Course(500, 0, 3);
        readings[^2] = readings[^2] with { Points = 420 };
        var demand = Follow(readings);
        Assert.InRange(demand.Loss, 0, 10);
        Assert.True(demand.NeededAllAlong < 20);
    }

    [Theory]
    [InlineData(1529, 1034)] // the Oak Sage dies
    [InlineData(1034, 1529)] // and is cast again
    public void Life_that_goes_with_all_of_it_was_struck_off_by_nobody(double before, double after)
    {
        var readings = Enumerable.Range(0, 30).Select(i => new VitalReading(T0.AddSeconds(i / 10.0), 0.7 * (i < 20 ? before : after), i < 20 ? before : after, null)).ToList();
        var demand = Follow(readings);
        Assert.InRange(demand.Loss, 0, 1);
        Assert.InRange(demand.Burst, 0, 1);
        Assert.InRange(demand.Hardest, 0, 1);
        readings.Add(readings[^1] with { At = T0.AddSeconds(3), Points = 0.4 * after });
        Assert.Equal(0.3 * after, Follow(readings).Burst, 0);
    }

    // (700 lost to Diablo's beam, the Oak Sage dead in it, told as 165: run4396 02:51:13, 29 December 2026.)
    [Theory]
    [InlineData(1907, 1111)]
    [InlineData(1111, 1907)]
    public void What_was_struck_off_before_all_their_life_changed_is_as_many_points_after_it(double before, double after)
    {
        var readings = Enumerable.Range(0, 20).Select(i => new VitalReading(T0.AddSeconds(i / 10.0), 0.9 * before, before, null)).ToList();
        readings.Add(new VitalReading(T0.AddSeconds(2), 0.9 * before - 400, before, null));
        readings.Add(new VitalReading(T0.AddSeconds(2.1), (0.9 * before - 400) / before * after, after, null));
        Assert.Equal(400, Follow(readings).Hardest, 0);
    }

    [Fact]
    public void A_burst_shows_at_once_and_fades()
    {
        var readings = Course(600, 0, 2);
        readings.Add(At(2.1, 350));
        Assert.Equal(250, Follow(readings).Burst, 0);
        for (var i = 1; i <= 30; i++)
            readings.Add(At(2.1 + i / 10.0, 350));
        Assert.InRange(Follow(readings).Burst, 20, 80);
    }

    [Fact]
    public void What_a_potion_gives_is_set_off_against_the_loss_it_hides()
    {
        // Life still while a greater one gives 23.4 a second: the character loses as much.
        var drunk = new PotionDrunk(ItemId.GreaterHealingPotion, T0.AddSeconds(-0.8));
        var steady = Enumerable.Range(0, 41).Select(i => At(i / 10.0, 400, (int)(100 * (400 + 180 - 2.34 * i) / Max))).ToList();
        var demand = Follow(steady, drunk);
        Assert.InRange(demand.Loss, 21, 25);
        Assert.InRange(demand.Working.Rate, 21, 25);
        // The same readings with none drunk: no loss.
        Assert.InRange(Follow([.. steady.Select(r => r with { Forecast = null })]).Loss, 0, 1);
    }

    [Fact]
    public void A_potion_that_gives_double_shows_by_the_game_s_forecast()
    {
        var drunk = new PotionDrunk(ItemId.GreaterHealingPotion, T0.AddSeconds(-0.8));
        List<VitalReading> rising = [.. Enumerable.Range(0, 21).Select(i => At(i / 10.0, 250 + 4.69 * i, (int)(100 * 610 / Max)))];
        var demand = Follow(rising, drunk);
        Assert.InRange(demand.Working.Rate, 44, 49);
        Assert.InRange(demand.Loss, 0, 8);
    }

    [Fact]
    public void A_potion_just_drunk_counts_before_it_shows_and_a_rejuvenation_leaves_no_slope()
    {
        var readings = Course(400, 0, 2);
        Assert.Equal(23.4, Follow(readings, new PotionDrunk(ItemId.GreaterHealingPotion, T0.AddSeconds(1.9))).Working.Rate, 1);
        // Falling 60 a second, healed by 35% at once: still falling as fast.
        var falling = Course(500, -60, 2);
        falling.AddRange(Enumerable.Range(1, 3).Select(i => At(2 + i / 10.0, 632 - 6 * i)));
        Assert.InRange(Follow(falling, new PotionDrunk(ItemId.RejuvenationPotion, T0.AddSeconds(1.5))).Loss, 45, 60);
    }

    [Fact]
    public void Too_short_a_history_is_no_need_that_stays()
    {
        Assert.Equal(0, Follow([At(0, 200)]).NeededAllAlong);
        Assert.True(Follow([At(0, 200)]).Needed > 60);
    }
}
