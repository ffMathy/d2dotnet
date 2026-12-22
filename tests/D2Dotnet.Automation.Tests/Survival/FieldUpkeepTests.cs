using D2Dotnet.Automation.Survival;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Survival;

public sealed class FieldUpkeepTests
{
    // Four seconds stood for mana five steps from fifteen Doom Knights, immune to their fire: they killed the mercenary, then came for them.
    [Fact]
    public void Their_mana_is_not_waited_for_beside_monsters_the_character_cannot_hurt()
    {
        Monster knight = new() { Id = new UnitId(1), Class = MonsterId.DoomKnight }, caster = new() { Id = new UnitId(2), Class = MonsterId.StormCaster };
        bool Immune(Monster m) => m.Class == MonsterId.DoomKnight;
        Assert.True(FieldUpkeep.StaysForMana([], Immune));
        Assert.True(FieldUpkeep.StaysForMana([caster], Immune));
        Assert.False(FieldUpkeep.StaysForMana([caster, knight], Immune));
    }

    // (A Druid's mana takes 120 s from none to full; 30 s stood at the Hellforge at 5 % for 50 %, run3870 19:46:31.)
    [Theory]
    [InlineData(5, 50, 15, 30, false)]
    [InlineData(30, 50, 15, 30, true)]
    [InlineData(5, 50, 100, 30, true)] // (gear that doubles it: 50 % in 30 s)
    [InlineData(30, 50, 15, 10, false)]
    public void Mana_is_waited_for_only_when_it_comes_back_in_time(int percent, int wanted, int bonus, int seconds, bool waits) =>
        Assert.Equal(waits, FieldUpkeep.ComesBack(percent, wanted, 120, bonus, TimeSpan.FromSeconds(seconds)));
}
