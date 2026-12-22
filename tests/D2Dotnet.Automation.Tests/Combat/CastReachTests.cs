using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Combat;

/// <summary>How far a skill is cast from: its missile's flight from the game's tables, at most the build's range.</summary>
public sealed class CastReachTests
{
    [Fact]
    public void A_missile_reaches_as_far_as_it_flies_and_never_beyond_the_builds_range()
    {
        // A Frozen Orb's orb: Vel 10 for 30 frames, some 14 subtiles; a Fire Ball's flies on past the screen's 20.
        var orb = new SkillTrait(SkillId.FrozenOrb, Element.Cold, ["frozenorb"], false, true) { MissileVelocity = 10, MissileFrames = 30 };
        var ball = new SkillTrait(SkillId.FireBall, Element.Fire, ["fireball"], false, true) { MissileVelocity = 20, MissileFrames = 50 };
        var meteor = new SkillTrait(SkillId.Meteor, Element.Fire, ["meteor"], false, true);
        Assert.Equal(14, CastReach.Of(orb, 20));
        Assert.Equal(20, CastReach.Of(ball, 20));
        // One that comes down where it is aimed reaches as far as the build casts; so does one unknown.
        Assert.Equal(20, CastReach.Of(meteor, 20));
        Assert.Equal(20, CastReach.Of(null, 20));
        // A Druid's shorter range holds for a skill that flies further (Fissure's profile range of 12).
        Assert.Equal(12, CastReach.Of(ball, 12));
    }

    [GoldenFact]
    public void Every_classes_skills_reach_from_the_games_own_missiles()
    {
        var traits = GoldenGame.Install!.Data.SkillTraits;
        Assert.Equal((10, 30), (traits.Find(SkillId.FrozenOrb)!.MissileVelocity, traits.Find(SkillId.FrozenOrb)!.MissileFrames));
        Assert.Equal(14, CastReach.Of(traits.Find(SkillId.FrozenOrb), 20));
        Assert.Equal(20, CastReach.Of(traits.Find(SkillId.FireBall), 20));
        Assert.Equal(20, CastReach.Of(traits.Find(SkillId.BoneSpear), 20));
        Assert.Equal(20, CastReach.Of(traits.Find(SkillId.Meteor), 20));
        // The boulder, not its coming up out of the ground (3 for 5 frames: a reach of 3).
        Assert.Equal((8, 50), (traits.Find(SkillId.MoltenBoulder)!.MissileVelocity, traits.Find(SkillId.MoltenBoulder)!.MissileFrames));
        Assert.Equal(18, CastReach.Of(traits.Find(SkillId.MoltenBoulder), 20));
        Assert.Equal(14, CastReach.Of(traits.Find(SkillId.Firestorm), 20));
    }

    [Fact]
    // (Kessra, the Trap Assassin, their reach taken for a swing's 3 with traps only in their table, gave up 121 of 134 fights
    // "no shot", run3822, 21 December 2026.)
    public void A_trapper_with_a_trap_to_lay_reaches_their_builds_range_and_a_swing_s_without_one()
    {
        var reach = new CastReach(CharacterProfileProvider.Default, () => throw new InvalidOperationException("No table is read here."), () => null) { Difficulty = () => Difficulty.Normal };
        MainPlayer Character(params (SkillId Id, ushort Level)[] skills) => new()
        {
            Class = CharacterClass.Assassin, IsMainPlayer = true, Name = "Ayla",
            BaseStats = new StatList([new Stat(StatId.Level, 24)]),
            Skills = skills.ToDictionary(s => s.Id, s => new SkillPoints(s.Level, 0, 0)),
        };
        var trapper = Character((SkillId.LightningSentry, 1), (SkillId.ChargedBoltSentry, 13));
        Assert.Equal(CombatKind.Trapper, CharacterProfileProvider.Default.For(trapper).Style.Kind);
        Assert.Equal(CharacterProfileProvider.Default.For(trapper).Style.CastRange, reach.For(trapper));
        Assert.Equal(CastReach.Least, reach.For(Character()));
    }
}
