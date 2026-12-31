using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Tests.Session;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Combat;

/// <summary>The hands changed for a curse from the weapon swap, and their own weapon back in them.</summary>
public sealed class WeaponSwapHandsTests
{
    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 2)] // the first press lost
    [InlineData(2, 3)]
    public async Task The_swap_key_is_pressed_until_the_hands_wanted_are_in_use(int lost, int pressed)
    {
        var clock = new FakeClock();
        var (hands, presses) = (false, 0);
        void Press()
        {
            if (++presses > lost)
                hands = !hands;
        }

        Assert.True(await WeaponSwapCast.HandsAsync(() => hands, Press, () => false, clock, CancellationToken.None));
        Assert.True(hands);
        Assert.Equal(pressed, presses);
    }

    [Fact]
    public async Task No_key_is_pressed_for_hands_already_in_use_and_a_dead_key_is_given_up()
    {
        var presses = 0;
        Assert.True(await WeaponSwapCast.HandsAsync(() => true, () => presses++, () => false, new FakeClock(), CancellationToken.None));
        Assert.Equal(0, presses);
        Assert.False(await WeaponSwapCast.HandsAsync(() => false, () => presses++, () => false, new FakeClock(), CancellationToken.None));
        Assert.InRange(presses, 1, 8);
    }

    [Fact]
    public void The_curse_borrows_the_last_key_and_never_the_way_home()
    {
        SkillId[] bound = [SkillId.LightningSentry, SkillId.PsychicHammer, SkillId.TomeOfTownPortal];
        Assert.Equal([SkillId.LightningSentry, SkillId.TomeOfTownPortal, SkillId.LowerResist], WeaponSwapCast.WithKeyFor(SkillId.LowerResist, bound));
        Assert.Equal(bound, WeaponSwapCast.WithKeyFor(SkillId.PsychicHammer, bound));
    }

    [Theory]
    [InlineData(4, 11, 64, true)] // the wand in hand, the sword on the swap
    [InlineData(4, 11, 0, true)] // and its last charge cast
    [InlineData(11, 4, 64, false)]
    [InlineData(4, 1, 64, false)] // no other weapon to take
    public void The_wand_in_their_hands_is_told_from_the_one_on_the_swap(int wand, int sword, int charges, bool wrong)
    {
        Item[] items =
        [
            new() { Class = ItemId.BoneWand, Location = ItemLocation.Equipped, Position = new Point(wand, 0),
                Stats = new StatList([new Stat(StatId.ItemChargedSkill, (67 << 8) + charges, ((int)SkillId.LowerResist << 6) + 1)]) },
            new() { Class = ItemId.BattleSword, Location = ItemLocation.Equipped, Position = new Point(sword, 0) },
        ];
        Assert.Equal(wrong, WeaponSwapCast.WrongHands(items, SkillId.LowerResist));
    }
}
