using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Tests.Data;

/// <summary>
/// <see cref="SkillTraits"/> over libd2's classic skills.txt and missiles.txt (the Sorceress's skills are the same in
/// D2R; the SampleBot's own tables are compared against the installed game in D2Dotnet.Automation.Tests), and over a
/// hand-made table for the rules' edges.
/// </summary>
public sealed class SkillTraitsTests
{
    private static readonly Lazy<GameDatabase> _db = new(() => new GameDatabase(Fixtures.LibD2Files));

    private static SkillTrait Trait(SkillId skill) => _db.Value.SkillTraits.Find(skill) ?? throw new InvalidOperationException($"No {skill}.");

    [Theory]
    [InlineData(SkillId.FireBolt, Element.Fire, false, false)]
    [InlineData(SkillId.FireBall, Element.Fire, false, true)]
    [InlineData(SkillId.Meteor, Element.Fire, true, true)]
    [InlineData(SkillId.IceBolt, Element.Cold, false, false)]
    [InlineData(SkillId.IceBlast, Element.Cold, false, false)]
    [InlineData(SkillId.GlacialSpike, Element.Cold, false, false)]
    [InlineData(SkillId.Blizzard, Element.Cold, true, true)]
    [InlineData(SkillId.FrozenOrb, Element.Cold, true, true)]
    [InlineData(SkillId.ChargedBolt, Element.Lightning, false, false)]
    [InlineData(SkillId.Lightning, Element.Lightning, true, false)]
    [InlineData(SkillId.ChainLightning, Element.Lightning, true, true)]
    public void TheSorceressesAttacks_HaveTheirElement_PierceAndArea(SkillId skill, Element element, bool pierces, bool area)
    {
        var trait = Trait(skill);

        Assert.Equal(element, trait.Element);
        Assert.Equal(pierces, trait.Pierces);
        Assert.Equal(area, trait.Area);
    }

    [Fact]
    public void Resistance_IsTheElementsStat()
    {
        Assert.Equal(StatId.FireResist, Trait(SkillId.Meteor).Resistance);
        Assert.Equal(StatId.ColdResist, Trait(SkillId.FrozenOrb).Resistance);
        Assert.Equal(StatId.LightningResist, Trait(SkillId.Nova).Resistance);
        Assert.Null(Trait(SkillId.Teleport).Resistance);
    }

    [Fact]
    public void Missiles_AreTheServersMissiles_EachOnce()
    {
        Assert.Equal(["meteorcenter"], Trait(SkillId.Meteor).Missiles);
        Assert.Equal(["firebolt"], Trait(SkillId.FireBolt).Missiles);
        Assert.Empty(Trait(SkillId.Teleport).Missiles);
        Assert.False(Trait(SkillId.Teleport).Pierces);
        Assert.False(Trait(SkillId.Teleport).Area);
    }

    [Fact]
    public void OwnersOf_FollowsSubMissiles_AndMissilesSkillColumn()
    {
        var traits = _db.Value.SkillTraits;

        // Meteor's flames: meteorcenter's hit sub-missile (missiles.txt names no skill for them).
        Assert.Contains(SkillId.Meteor, traits.OwnersOf("meteorfire"));
        // The fire wall: firewallmaker's sub-missile, and missiles.txt's Skill column.
        Assert.Contains(SkillId.FireWall, traits.OwnersOf("firewall"));
        Assert.Contains(SkillId.FireWall, traits.OwnersOf("FIREWALLMAKER"));
        Assert.Contains(SkillId.Blaze, traits.OwnersOf("blaze"));
        Assert.Empty(traits.OwnersOf("no such missile"));
    }

    [Fact]
    public void WithoutMissilesTxt_SkillsHaveTheirElementAndNoMissileTraits()
    {
        var db = new GameDatabase(SyntheticGame.Files().Add("data/global/excel/skills.txt",
            "skill\t*Id\tcharclass\tEType\tsrvmissile\nFire Bolt\t36\tsor\tfire\tfirebolt\nTeleport\t54\tsor\t\t\n"));

        var fireBolt = db.SkillTraits.Find(SkillId.FireBolt)!;
        Assert.Equal(Element.Fire, fireBolt.Element);
        Assert.Equal(["firebolt"], fireBolt.Missiles);
        Assert.False(fireBolt.Pierces);
        Assert.False(fireBolt.Area);
        Assert.Null(db.SkillTraits.Find(SkillId.FireBall));
    }

    // (A Molten Boulder's first missile only comes up out of the ground: taken for its flight, its reach was 3; run3882, 22 December 2026.)
    [Fact]
    public void AMissileThatBecomesAnother_FliesAsThatOne()
    {
        var db = new GameDatabase(SyntheticGame.Files()
            .Add("data/global/excel/skills.txt",
                "skill\t*Id\tcharclass\tEType\tsrvmissile\n" +
                "Molten Boulder\t229\tdru\tfire\temerge\n" +
                "Fire Bolt\t36\tsor\tfire\tbolt\n")
            .Add("data/global/excel/missiles.txt",
                "Missile\tId\tVel\tRange\tpSrvHitFunc\tHitSubMissile1\n" +
                "emerge\t1\t3\t5\t48\tboulder\n" +
                "boulder\t2\t8\t50\t47\tfire\n" +
                "fire\t3\t\t37\t\t\n" +
                "bolt\t4\t20\t30\t29\tboulder\n"));
        var boulder = db.SkillTraits.Find(SkillId.MoltenBoulder)!;
        Assert.Equal((8, 50), (boulder.MissileVelocity, boulder.MissileFrames));
        // What bursts into others at its end has its own flight.
        var bolt = db.SkillTraits.Find(SkillId.FireBolt)!;
        Assert.Equal((20, 30), (bolt.MissileVelocity, bolt.MissileFrames));
    }

    [Fact]
    public void Rules_ReadCollideKill_TheChain_TheExplosion_AndSubMissiles()
    {
        var db = new GameDatabase(SyntheticGame.Files()
            .Add("data/global/excel/skills.txt",
                "skill\t*Id\tcharclass\tEType\tsrvmissile\tsrvmissilea\n" +
                "Fire Bolt\t36\tsor\tfire\tbolt\t\n" +
                "Fire Ball\t47\tsor\tfire\tball\t\n" +
                "Lightning\t49\tsor\tltng\tbeam\t\n" +
                "Chain Lightning\t53\tsor\tltng\t\tchain\n" +
                "Blizzard\t59\tsor\tcold\t\tcenter\n")
            .Add("data/global/excel/missiles.txt",
                "Missile\tId\tCollideKill\tpSrvHitFunc\tsHitPar1\tSubMissile1\tHitSubMissile1\tExplosionMissile\tSkill\n" +
                "bolt\t1\t1\t\t\t\t\tboltlook\tFire Bolt\n" +
                "ball\t2\t1\t1\t4\t\t\t\t\n" +
                "beam\t3\t\t\t\t\t\t\t\n" +
                "chain\t4\t1\t12\t0\t\t\t\t\n" +
                "center\t5\t\t\t\tshard\t\t\t\n" +
                "shard\t6\t\t\t\t\t\t\t\n" +
                "boltlook\t7\t\t\t\t\t\t\t\n"));
        var traits = db.SkillTraits;

        Assert.False(traits.Find(SkillId.FireBolt)!.Pierces);
        Assert.False(traits.Find(SkillId.FireBolt)!.Area); // its explosion is only the hit's look
        Assert.False(traits.Find(SkillId.FireBall)!.Pierces);
        Assert.True(traits.Find(SkillId.FireBall)!.Area);
        Assert.True(traits.Find(SkillId.Lightning)!.Pierces);
        Assert.False(traits.Find(SkillId.Lightning)!.Area);
        Assert.True(traits.Find(SkillId.ChainLightning)!.Pierces);
        Assert.True(traits.Find(SkillId.ChainLightning)!.Area);
        Assert.True(traits.Find(SkillId.Blizzard)!.Pierces);
        Assert.True(traits.Find(SkillId.Blizzard)!.Area);
        Assert.Contains(SkillId.Blizzard, traits.OwnersOf("shard"));
        Assert.Contains(SkillId.FireBolt, traits.OwnersOf("boltlook"));
    }
}
