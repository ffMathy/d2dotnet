using D2Dotnet.Automation.Survival;

namespace D2Dotnet.Automation.Tests.Survival;

/// <summary><see cref="PidController"/>: each part alone, the filter, the windup, uneven samples, and starting anew.</summary>
public sealed class PidControllerTests
{
    private static readonly DateTime T0 = new(2026, 12, 14, 12, 0, 0, DateTimeKind.Utc);

    private static PidOutput Follow(PidGains gains, double setpoint, double max, params (double At, double Value)[] samples)
    {
        var pid = new PidController(gains);
        var output = default(PidOutput);
        foreach (var (at, value) in samples)
            output = pid.Step(output.State, setpoint, value, T0.AddSeconds(at), 0, max);
        return output;
    }

    private static (double, double)[] Ramp(double from, double slope, double seconds, double every) =>
        [.. Enumerable.Range(0, (int)Math.Round(seconds / every) + 1).Select(i => (i * every, from + slope * i * every))];

    [Fact]
    public void P_answers_the_error()
    {
        Assert.Equal(10, Follow(new() { Proportional = 0.5 }, 100, 1000, (0, 80)).Output);
        Assert.Equal(0, Follow(new() { Proportional = 0.5 }, 100, 1000, (0, 120)).Output); // (the least is 0)
        Assert.Equal(5, Follow(new() { Proportional = 0.5 }, 100, 5, (0, 80)).Output);
        Assert.Equal(10, Follow(new() { Proportional = 0.5 }, 100, 5, (0, 80)).Wanted);
    }

    [Fact]
    public void I_adds_up_an_error_that_stays_and_stops_at_the_limit()
    {
        var gains = new PidGains { Proportional = 0, Integral = 0.1 };
        Assert.Equal(10, Follow(gains, 100, 1000, Ramp(90, 0, 10, 0.5)).I, 6);
        // Saturated at 4: no more is added, so it comes off as soon as the error turns.
        var full = Ramp(90, 0, 60, 0.5);
        Assert.InRange(Follow(gains, 100, 4, full).I, 3, 4);
        Assert.InRange(Follow(gains, 100, 4, [.. full, (61, 130), (62, 130)]).I, 0, 1);
        Assert.Equal(2, Follow(gains with { IntegralLimit = 2 }, 100, 1000, full).I);
    }

    [Fact]
    public void D_follows_the_measurement_and_not_a_moved_setpoint()
    {
        var gains = new PidGains { Proportional = 0, Derivative = 1, DerivativeFilter = TimeSpan.FromSeconds(0.5) };
        Assert.Equal(30, Follow(gains, 0, 1000, Ramp(500, -30, 5, 0.1)).D, 1);
        var pid = new PidController(gains);
        var one = pid.Step(default, 50, 40, T0, 0, 1000);
        Assert.Equal(0, pid.Step(one.State, 500, 40, T0.AddSeconds(1), 0, 1000).D);
    }

    [Fact]
    public void One_noisy_sample_shows_by_the_filter_only()
    {
        var gains = new PidGains { Proportional = 0, Derivative = 1, DerivativeFilter = TimeSpan.FromSeconds(1) };
        var noisy = Follow(gains, 0, 1000, [.. Ramp(500, 0, 3, 0.1), (3.1, 480), (3.2, 500)]).D;
        Assert.InRange(Math.Abs(noisy), 0, 3); // (unfiltered: 200 a second)
    }

    [Fact]
    public void Uneven_samples_of_the_same_course_give_the_same_answer()
    {
        var gains = new PidGains { Proportional = 0.2, Integral = 0.02, Derivative = 1 };
        var even = Follow(gains, 600, 1000, Ramp(700, -40, 4, 0.1));
        var uneven = Follow(gains, 600, 1000, [.. Ramp(700, -40, 4, 0.1).Where((_, i) => i % 7 is 0 or 2 or 3 || i == 40)]);
        Assert.Equal(even.D, uneven.D, 6);
        Assert.Equal(even.Output, uneven.Output, 0);
    }

    [Fact]
    public void A_long_gap_or_a_clock_set_back_starts_it_anew_and_the_same_time_twice_adds_nothing()
    {
        var gains = new PidGains { Proportional = 0, Integral = 0.1, Derivative = 1 };
        Assert.Equal(0, Follow(gains, 100, 1000, [.. Ramp(90, -5, 2, 0.5), (9, 20)]).Output);
        Assert.Equal(0, Follow(gains, 100, 1000, [.. Ramp(90, -5, 2, 0.5), (1, 20)]).Output);
        var once = Follow(gains, 100, 1000, Ramp(90, -5, 2, 0.5));
        Assert.Equal(once.Output, Follow(gains, 100, 1000, [.. Ramp(90, -5, 2, 0.5), (2, 80)]).Output);
    }

    [Fact]
    public void Moved_by_something_else_gives_no_slope()
    {
        var pid = new PidController(new() { Proportional = 0, Derivative = 1 });
        var before = pid.Step(default, 500, 300, T0, 0, 1000);
        Assert.Equal(0, pid.Step(before.State.MovedTo(550), 500, 550, T0.AddSeconds(0.1), 0, 1000).D);
    }
}
