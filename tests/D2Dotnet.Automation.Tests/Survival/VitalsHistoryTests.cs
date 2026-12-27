using D2Dotnet.Automation.Survival;

namespace D2Dotnet.Automation.Tests.Survival;

/// <summary>Stage 25 of the architecture's migration: <see cref="VitalsHistory"/>, the SampleBot's _lifeSeen queue moved.</summary>
public sealed class VitalsHistoryTests
{
    private static readonly DateTime T0 = new(2026, 12, 11, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Readings_older_than_10_seconds_are_dropped()
    {
        var vitals = new VitalsHistory();
        vitals.Add(T0, 90);
        vitals.Add(T0.AddSeconds(2), 80);
        vitals.Add(T0.AddSeconds(10), 70);
        Assert.Equal([90, 80, 70], vitals.Seen.Select(l => l.Life));
        vitals.Add(T0.AddSeconds(10.5), 60);
        Assert.Equal([80, 70, 60], vitals.Seen.Select(l => l.Life));
    }

    [Fact]
    public void The_hardest_blow_is_the_largest_fall_between_two_readings_kept()
    {
        var vitals = new VitalsHistory();
        Assert.Equal(0, vitals.HardestBlow);
        foreach (var (at, life) in new[] { (0.0, 90), (0.1, 70), (0.2, 85), (0.3, 82) })
            vitals.Add(T0.AddSeconds(at), life);
        Assert.Equal(20, vitals.HardestBlow);
        vitals.Add(T0.AddSeconds(10.15), 80); // (the blow of 20 is older than 10 s now)
        Assert.Equal(3, vitals.HardestBlow);
    }

    [Fact]
    public void An_area_load_forgets_what_was_read_before_it()
    {
        var vitals = new VitalsHistory();
        vitals.Add(new LifeReading(T0, 90), AreaId.BloodMoor);
        vitals.Add(new LifeReading(T0.AddSeconds(1), 40), AreaId.BloodMoor);
        Assert.Equal(2, vitals.Seen.Count);
        vitals.Add(new LifeReading(T0.AddSeconds(2), 100), AreaId.RogueEncampment);
        Assert.Equal([100], vitals.Seen.Select(l => l.Life));
    }

    [Fact]
    public void The_highest_within_2_seconds_shows_a_fall()
    {
        var vitals = new VitalsHistory();
        vitals.Add(T0, 99);
        vitals.Add(T0.AddSeconds(1), 80);
        vitals.Add(T0.AddSeconds(2.5), 40);
        var now = T0.AddSeconds(2.5);
        // 99 was read 2.5 s ago: past the 2 s; 80 within them.
        Assert.Equal(80, vitals.HighestWithin(now, TimeSpan.FromSeconds(2), 40));
        vitals.Clear();
        Assert.Empty(vitals.Seen);
        Assert.Equal(40, vitals.HighestWithin(now, TimeSpan.FromSeconds(2), 40));
    }
}
