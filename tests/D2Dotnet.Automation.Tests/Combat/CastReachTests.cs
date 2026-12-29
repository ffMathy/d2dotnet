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

    // (Diablo's beam goes past one at arm's length: a third of a Druid's life in 3 s from 5 to 7 off, next to nothing from 2 to 3; run4395 02:07-02:14, 29 December 2026.)
    [Theory]
    [InlineData(CharacterClass.Druid, MonsterId.Diablo, true)]
    [InlineData(CharacterClass.Druid, MonsterId.Mephisto, false)]
    [InlineData(CharacterClass.Sorceress, MonsterId.Diablo, false)]
    public void One_who_casts_from_close_by_goes_in_under_the_beam_of_Diablo(CharacterClass who, MonsterId boss, bool goesIn)
    {
        var reach = new CastReach(CharacterProfileProvider.Default, () => throw new InvalidOperationException("No table is read here."), () => null);
        var player = new MainPlayer { Class = who, IsMainPlayer = true, Name = "Ayla", BaseStats = new StatList([new Stat(StatId.Level, 79)]) };
        var whole = reach.For(player);
        Assert.Equal(goesIn ? 4 : whole, reach.For(player, new Monster { Id = new UnitId(1), Class = boss, Type = MonsterType.Unique }));
        Assert.True(whole > 4);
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

    // (Ysmira, a Sorceress with a Leadcrow, walked up to a swing's reach with it once their mana was out, run3983, 24 December 2026.)
    [GoldenTheory]
    [InlineData(CharacterClass.Sorceress, true, 500, 27, 20)]
    [InlineData(CharacterClass.Necromancer, true, 500, 27, 20)]
    [InlineData(CharacterClass.Sorceress, true, 500, 26, 3)] // a point of Dexterity short: it hangs in the hand
    [InlineData(CharacterClass.Sorceress, true, 0, 27, 3)] // no bolts left
    [InlineData(CharacterClass.Sorceress, false, 500, 27, 3)] // a staff
    [InlineData(CharacterClass.Barbarian, true, 500, 27, 3)] // a build of the front line
    public void Without_a_skill_to_cast_a_crossbow_reaches_the_range_of_a_build_from_afar(CharacterClass characterClass, bool crossbow, int bolts, int dexterity, int reaches)
    {
        var data = GoldenGame.Install!.Data;
        Item Worn(ItemId id, int hand, params Stat[] stats) => new()
        {
            Id = new UnitId((uint)hand), Class = id, Info = data.Items.FirstOrDefault(i => i.Id == id), Location = ItemLocation.Equipped, Position = new Point(hand, 0), Stats = new StatList(stats),
        };
        Item[] worn = [Worn(crossbow ? ItemId.LightCrossbow : ItemId.ShortStaff, 4), Worn(ItemId.Bolts, 5, new Stat(StatId.Quantity, bolts))];
        var reach = new CastReach(CharacterProfileProvider.Default, () => data.SkillTraits, () => null) { Difficulty = () => Difficulty.Normal, Weapons = new(data, () => worn) };
        var player = new MainPlayer { Class = characterClass, IsMainPlayer = true, Name = "Ayla", BaseStats = new StatList([new Stat(StatId.Level, 12), new Stat(StatId.Strength, 40), new Stat(StatId.Dexterity, dexterity)]) };
        Assert.Equal(reaches, reach.For(player));
    }
}
