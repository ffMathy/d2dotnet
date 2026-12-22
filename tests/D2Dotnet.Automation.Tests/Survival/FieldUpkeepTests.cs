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
}
