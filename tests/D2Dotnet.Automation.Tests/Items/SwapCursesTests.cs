using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Items;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Items;

/// <summary>The wand whose curse is wanted on the weapon swap: which one is still missing.</summary>
public sealed class SwapCursesTests
{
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
