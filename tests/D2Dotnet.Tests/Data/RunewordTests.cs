using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Tests.Data;

public class RunewordTests
{
    // Leaf and a made-up armour runeword, with the tables they need: two runes in misc.txt, the properties, the stats.
    private static GameDatabase Database() => new(SyntheticGame.Files()
        .Add("data/global/excel/misc.txt", SyntheticGame.Misc + "\nTir Rune\t1\tr03\t\t1\t1\trune\nRal Rune\t1\tr08\t\t1\t1\trune\n")
        .Add("data/global/excel/skills.txt", "skill\t*Id\tcharclass\nAttack\t0\t\nFire Bolt\t36\tsor\nWarmth\t37\tsor\n")
        .Add("data/global/excel/properties.txt",
            "code\t*Enabled\tfunc1\tstat1\tset1\tval1\tfunc2\tstat2\tset2\tval2\tfunc3\tstat3\tset3\tval3\tfunc4\tstat4\tset4\tval4\n" +
            "fireskill\t1\t21\titem_elemskill\t\t1\t\t\t\t\t\t\t\t\t\t\t\t\n" +
            "skill\t1\t22\titem_singleskill\t\t\t\t\t\t\t\t\t\t\t\t\t\t\n" +
            "res-cold\t1\t1\tcoldresist\t\t\t\t\t\t\t\t\t\t\t\t\t\t\n" +
            "res-all\t1\t1\tfireresist\t\t\t3\tlightresist\t\t\t3\tcoldresist\t\t\t3\tpoisonresist\t\t\n" +
            "cast2\t1\t8\titem_fastercastrate\t\t\t\t\t\t\t\t\t\t\t\t\t\t\n" +
            "dmg%\t1\t7\t\t\t\t\t\t\t\t\t\t\t\t\t\t\t\n" +
            "cast-skill\t1\t11\titem_skillongethit\t\t\t\t\t\t\t\t\t\t\t\t\t\t\n")
        .Add("data/global/excel/itemstatcost.txt",
            "Stat\t*ID\nfireresist\t39\nlightresist\t41\ncoldresist\t43\npoisonresist\t45\nitem_fastercastrate\t105\nitem_singleskill\t107\nitem_elemskill\t126\nitem_skillongethit\t201\n")
        .Add("data/global/excel/runes.txt",
            "Name\t*Rune Name\tcomplete\titype1\titype2\tetype1\tRune1\tRune2\tT1Code1\tT1Param1\tT1Min1\tT1Max1\tT1Code2\tT1Param2\tT1Min2\tT1Max2\tT1Code3\tT1Param3\tT1Min3\tT1Max3\n" +
            "Runeword1\tLeaf\t1\tstaf\t\t\tr03\tr08\tfireskill\t\t3\t3\tskill\tFire Bolt\t3\t3\tres-cold\t\t33\t33\n" +
            "Runeword2\tWard\t1\ttors\t\tshie\tr08\tr08\tres-all\t\t10\t20\tcast2\t\t25\t25\tcast-skill\t5\t10\t10\n" +
            "Runeword3\tUnfinished\t0\ttors\t\t\tr03\t\tdmg%\t\t100\t200\t\t\t\t\t\t\t\t\n")
        .Add("data/global/excel/gems.txt",
            "name\tcode\tweaponMod1Code\tweaponMod1Param\tweaponMod1Min\tweaponMod1Max\thelmMod1Code\thelmMod1Param\thelmMod1Min\thelmMod1Max\tshieldMod1Code\tshieldMod1Param\tshieldMod1Min\tshieldMod1Max\n" +
            "Ral Rune\tr08\tdmg%\t\t5\t5\tres-all\t\t5\t5\tres-cold\t\t35\t35\n"));

    [Fact]
    public void Runewords_ComeWithTheirRunesInOrder_TypesAndProperties()
    {
        var db = Database();
        var leaf = db.Runewords.Single(r => r.Name == "Leaf");

        Assert.True(leaf.Enabled);
        Assert.Equal(["r03", "r08"], leaf.Runes.Select(r => db.Items.Find(r)!.Code));
        Assert.Equal(["staf"], leaf.Types);
        Assert.Equal(3, leaf.Properties.Count);
        Assert.False(db.Runewords.Single(r => r.Name == "Unfinished").Enabled);
        Assert.Equal(["shie"], db.Runewords.Single(r => r.Name == "Ward").ExcludedTypes);
    }

    [Fact]
    public void StatsOf_TurnsPropertiesIntoTheStatsTheySet()
    {
        var db = Database();
        var leaf = db.StatsOf(db.Runewords.Single(r => r.Name == "Leaf").Properties);

        // +3 to Fire Skills: the element (1, fire) from properties.txt's val column; +3 to Fire Bolt by its name.
        Assert.Contains(new Stat(StatId.FireSkills, 3, 1), leaf);
        Assert.Contains(new Stat(StatId.SingleSkill, 3, (ushort)SkillId.FireBolt), leaf);
        Assert.Contains(new Stat(StatId.ColdResist, 33), leaf);
    }

    [Fact]
    public void StatsOf_RollsInTheRange_SpreadsResAll_AndSkipsChancesToCast()
    {
        var db = Database();
        var ward = db.Runewords.Single(r => r.Name == "Ward").Properties;

        var middle = db.StatsOf(ward);
        Assert.Equal(15, middle.Single(s => s.Id == StatId.FireResist).Value);
        Assert.Equal(15, middle.Single(s => s.Id == StatId.PoisonResist).Value);
        Assert.Equal(25, middle.Single(s => s.Id == StatId.FasterCastRate).Value);
        Assert.Equal(5, middle.Count); // the chance to cast sets nothing that lasts
        Assert.Equal(20, db.StatsOf(ward, roll: 1).Single(s => s.Id == StatId.LightningResist).Value);
    }

    [Fact]
    public void Gems_GiveTheirBonusesByWhereTheyAreSocketed()
    {
        var db = Database();
        var ral = db.Gems.Values.Single();

        Assert.Equal("dmg%", ral.Weapon.Single().Code);
        Assert.Equal("res-all", ral.Helm.Single().Code);
        Assert.Equal(35, ral.Shield.Single().Max);
        Assert.Contains(new Stat(StatId.EnhancedDamage, 5), db.StatsOf(ral.Weapon));
    }
}
