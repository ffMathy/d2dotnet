namespace D2Dotnet.Automation.Tests.Steps;

/// <summary>Where the aim is put when the spot itself cannot be aimed at (<see cref="GameWindowAim.InReach"/>).</summary>
public sealed class AimReachTests
{
    private static readonly Point Feet = new(15092, 5043), Spot = new(15073, 5029);

    // (A hop of 24 steps off the window was brought halfway; run4296 01:57:36, 28 December 2026.)
    [Fact]
    public void A_spot_that_can_be_told_is_aimed_at_itself_however_far() =>
        Assert.Equal(Spot, GameWindowAim.InReach(Feet, Spot, _ => true));

    [Fact]
    public void One_under_the_panel_is_aimed_at_as_far_on_the_way_as_is_clear_of_it()
    {
        var at = GameWindowAim.InReach(Feet, Spot, p => p.DistanceTo(Feet) < 20);

        Assert.InRange(at.DistanceTo(Feet), 18, 20);
        Assert.InRange(at.DistanceTo(Spot), 3, 6);
    }

    [Fact]
    public void With_nowhere_clear_the_spot_itself_is_kept() =>
        Assert.Equal(Spot, GameWindowAim.InReach(Feet, Spot, _ => false));
}
