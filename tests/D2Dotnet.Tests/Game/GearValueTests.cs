using D2Dotnet.Game;

namespace D2Dotnet.Tests.Game;

public class GearValueTests
{
    private static uint _ids;

    private static Item Gear(params Stat[] stats) => new() { Id = new UnitId(++_ids), IsIdentified = true, Stats = new StatList(stats) };

    // A fire Sorceress: Meteor and Fire Ball maxed, Teleport one point; their fire spells are skill tab 8.
    private static readonly GearNeeds FireSorceress = new()
    {
        Class = CharacterClass.Sorceress,
        Caster = true,
        SpellElement = Element.Fire,
        Skills = new Dictionary<SkillId, double> { [SkillId.Meteor] = 12, [SkillId.FireBall] = 12, [SkillId.Teleport] = 1 },
        SkillTabs = new Dictionary<int, double> { [8] = 25 },
        ElementSkills = 25,
    };

    [Fact]
    public void Resistance_PastTheCap_IsWorthLittle_SoTheMissingElementWins()
    {
        // Lightning at 90 already (75 from an amulet, 15 from a ring): a better lightning ring for that ring adds next to
        // nothing, a fire one a lot.
        var worn = new List<Item> { Gear(new Stat(StatId.LightningResist, 15)), Gear(new Stat(StatId.LightningResist, 75)) };
        var lightning = Gear(new Stat(StatId.LightningResist, 22));
        var fire = Gear(new Stat(StatId.FireResist, 20));

        Assert.True(GearValue.Gain(fire, worn, FireSorceress, replaced: worn[0]) > 0);
        Assert.True(GearValue.Gain(fire, worn, FireSorceress, replaced: worn[0]) > GearValue.Gain(lightning, worn, FireSorceress, replaced: worn[0]) + 15);
    }

    [Fact]
    public void Resistance_TheDifficultysPenalty_CountsAgainstIt()
    {
        // At 75 lightning from gear: worth nothing more in Normal, but in Hell (-100) the character is at -25 and wants it all.
        var worn = new List<Item> { Gear(new Stat(StatId.LightningResist, 75)) };
        var more = Gear(new Stat(StatId.LightningResist, 30));
        var hell = FireSorceress with { Difficulty = Difficulty.Hell };

        Assert.True(GearValue.Gain(more, worn, FireSorceress) < 2);
        Assert.Equal(30 * GearValue.ResistPoint, GearValue.Gain(more, worn, hell), 3);
    }

    [Fact]
    public void SingleSkill_CountsOnlyForSkillsTheCharacterUses()
    {
        var iceBolt = Gear(new Stat(StatId.SingleSkill, 3, (ushort)SkillId.IceBolt));
        var meteor = Gear(new Stat(StatId.SingleSkill, 3, (ushort)SkillId.Meteor));

        Assert.Equal(0, GearValue.Alone(iceBolt, FireSorceress));
        Assert.Equal(36, GearValue.Alone(meteor, FireSorceress));
    }

    [Fact]
    public void SkillTab_CountsOnlyForOwnPage()
    {
        var fire = Gear(new Stat(StatId.AddSkillTab, 2, 8));
        var cold = Gear(new Stat(StatId.AddSkillTab, 2, 10));

        Assert.Equal(50, GearValue.Alone(fire, FireSorceress));
        Assert.Equal(0, GearValue.Alone(cold, FireSorceress));
    }

    [Fact]
    public void ClassSkills_CountForEverySkillTheCharacterUses_NotForAnotherClass()
    {
        var character = Gear(new Stat(StatId.AddClassSkills, 1, (ushort)CharacterClass.Sorceress));
        var paladins = Gear(new Stat(StatId.AddClassSkills, 1, (ushort)CharacterClass.Paladin));

        Assert.Equal(25, GearValue.Alone(character, FireSorceress));
        Assert.Equal(0, GearValue.Alone(paladins, FireSorceress));
    }

    [Fact]
    public void Caster_ValuesCastRateAndMana_OverStrength()
    {
        var caster = Gear(new Stat(StatId.FasterCastRate, 20), new Stat(StatId.MaxMana, 20));
        var fighter = Gear(new Stat(StatId.Strength, 15), new Stat(StatId.Dexterity, 15));

        Assert.True(GearValue.Alone(caster, FireSorceress) > GearValue.Alone(fighter, FireSorceress) * 3);
    }

    [Fact]
    public void Gain_ReplacingTwoItems_WithOne_CountsBothOff()
    {
        // A staff for a wand and a shield: the shield's resistances go too.
        var wand = Gear(new Stat(StatId.SingleSkill, 1, (ushort)SkillId.FireBall));
        var shield = Gear(new Stat(StatId.FireResist, 40));
        var staff = Gear(new Stat(StatId.SingleSkill, 2, (ushort)SkillId.FireBall));
        var worn = new List<Item> { wand, shield };

        var gain = GearValue.Gain(staff, worn, FireSorceress, replaced: wand, alsoRemoved: [shield]);

        Assert.Equal(12 - 40 * GearValue.ResistPoint, gain, 3);
    }

    [Fact]
    public void ElementSkills_CountAsOwnElementsPage_NotEverySkill()
    {
        // +3 to Fire Skills: three levels of their fire spells (25 a level), not of Teleport too.
        Assert.Equal(75, GearValue.Alone(Gear(new Stat(StatId.FireSkills, 3, 1)), FireSorceress));
        Assert.Equal(0, GearValue.Alone(Gear(new Stat(StatId.FireSkills, 3, 1)), FireSorceress with { SpellElement = Element.Cold }));
    }
}
