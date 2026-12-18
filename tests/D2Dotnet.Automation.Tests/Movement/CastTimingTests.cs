using D2Dotnet.Automation.Movement;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Movement;

/// <summary>
/// Stage 41 of the architecture's migration (a behaviour: commit): the time between casts is her faster cast rate's breakpoint,
/// not 550 ms whatever her gear. A Sorceress at 0% is as before.
/// </summary>
public sealed class CastTimingTests
{
    private static MainPlayer Her(CharacterClass characterClass, int fcr) => new()
    {
        Class = characterClass,
        Stats = new StatList(fcr > 0 ? [new Stat(StatId.FasterCastRate, fcr)] : []),
    };

    [Theory]
    // (The Sorceress's breakpoints: 0, 9, 20, 37, 63, 105, 200 for 13 down to 7 frames.)
    [InlineData(0, 13)]
    [InlineData(8, 13)]
    [InlineData(9, 12)]
    [InlineData(20, 11)]
    [InlineData(37, 10)]
    [InlineData(63, 9)]
    [InlineData(105, 8)]
    [InlineData(200, 7)]
    public void A_sorceress_s_cast_lasts_her_breakpoint_s_frames(int fcr, int frames)
    {
        var her = Her(CharacterClass.Sorceress, fcr);
        Assert.Equal(frames, her.CastingFrames);
        Assert.Equal(TimeSpan.FromMilliseconds(frames * 40 + 30), new CastTiming().For(her));
    }

    [Fact]
    public void At_no_faster_cast_rate_a_sorceress_waits_as_before()
    {
        var timing = new CastTiming();
        Assert.Equal(timing.Cast, timing.For(Her(CharacterClass.Sorceress, 0)));
        Assert.Equal(TimeSpan.FromMilliseconds(550), timing.Cast);
    }

    [Fact]
    public void Without_breakpoints_the_old_time_whatever_her_gear()
    {
        var timing = new CastTiming { FromBreakpoints = false };
        Assert.Equal(TimeSpan.FromMilliseconds(550), timing.For(Her(CharacterClass.Sorceress, 105)));
    }

    [Fact]
    public void Another_class_casts_by_its_own_animation()
    {
        // (A Paladin's base cast is 16 frames: 15 at 0%.)
        Assert.Equal(TimeSpan.FromMilliseconds(15 * 40 + 30), new CastTiming().For(Her(CharacterClass.Paladin, 0)));
    }
}
