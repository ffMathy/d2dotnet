using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Items;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Items;

/// <summary>The wand whose curse is wanted on the weapon swap: which one is still missing.</summary>
public sealed class SwapCursesTests
{
    [Fact]
    public void One_on_foot_whose_attack_only_goes_round_them_wants_Teleport_from_a_staff_and_others_do_not()
    {
        static MainPlayer Of(CharacterProfile build, int level, params SkillId[] learned) => new()
        {
            Class = build.Class, Stats = new StatList([new Stat(StatId.Level, level)]), Skills = learned.ToDictionary(s => s, _ => new SkillPoints(1, 0, 0)),
        };
        var hammers = Profiles.Hammerdin with { Style = Profiles.Hammerdin.Phases[^1].Style };
        Assert.Equal([SkillId.Teleport], SwapCurses.WantedCharges(hammers, Of(hammers, 65), Difficulty.Hell));
        Assert.Empty(SwapCurses.WantedCharges(hammers, Of(hammers, 65), Difficulty.Normal));
        Assert.Empty(SwapCurses.WantedCharges(hammers, Of(hammers, 65, SkillId.Teleport), Difficulty.Hell)); // (An Enigma's.)
        Assert.Equal([SkillId.LowerResist], SwapCurses.WantedCharges(Profiles.Trapsin, Of(Profiles.Trapsin, 81), Difficulty.Hell));
        Assert.DoesNotContain(SkillId.Teleport, SwapCurses.WantedCharges(Profiles.BoneNecro, Of(Profiles.BoneNecro, 80), Difficulty.Hell));
        var staff = new Item
        {
            Class = ItemId.GnarledStaff, Location = ItemLocation.Equipped, Position = new Point(WeaponSkills.SwapWeaponHand, 0),
            Stats = new StatList([new Stat(StatId.ItemChargedSkill, (30 << 8) + 12, ((int)SkillId.Teleport << 6) + 3)]),
        };
        Assert.Empty(SwapCurses.Missing(hammers, Of(hammers, 65), Difficulty.Hell, [staff]));
        Assert.True(SwapCurses.Keeps(hammers, Of(hammers, 65), staff));
        Assert.False(SwapCurses.Keeps(Profiles.BoneNecro, Of(Profiles.BoneNecro, 80), staff));
    }

    [Theory]
    [InlineData(ItemLocation.Equipped, 64, false)] // on the swap
    [InlineData(ItemLocation.Inventory, 64, false)]
    [InlineData(ItemLocation.SharedStash, 64, false)]
    [InlineData(ItemLocation.Vendor, 64, true)] // not theirs yet
    [InlineData(ItemLocation.Equipped, 0, true)] // spent
    public void A_curse_is_missing_unless_a_weapon_they_have_holds_charges_of_it(ItemLocation where, int charges, bool missing)
    {
        foreach (var build in new[] { Profiles.Trapsin, Profiles.FireSorceress })
        {
            var character = new MainPlayer { Class = build.Class, Stats = new StatList([new Stat(StatId.Level, 81)]) };
            var wand = new Item
            {
                Class = ItemId.BoneWand, Location = where, Position = new Point(WeaponSkills.SwapWeaponHand, 0),
                Stats = new StatList([new Stat(StatId.ItemChargedSkill, (67 << 8) + charges, ((int)SkillId.LowerResist << 6) + 1)]),
            };
            SkillId[] expected = missing ? [SkillId.LowerResist] : [];
            Assert.Equal(expected, SwapCurses.Missing(build, character, Difficulty.Hell, [wand]));
        }
    }
}
