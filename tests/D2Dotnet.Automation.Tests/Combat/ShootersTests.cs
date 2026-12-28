using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Combat;

/// <summary>
/// Which monsters shoot, by the game's own tables: Thornwyn, a Druid, waited three times 4 s for Bone Archers to come round a
/// wall in the Jail (run3853 16:06:10-22, 22 December 2026), and archers never come.
/// </summary>
public sealed class ShootersTests
{
    private static Shooters Asked()
    {
        var data = GoldenGame.Install!.Data;
        return new Shooters(new MonsterStrength(data), data, new ThreatAssessmentTests.Acts(Difficulty.Normal));
    }

    private static Monster Of(uint id, MonsterId kind, MonsterType type = MonsterType.Normal) =>
        new() { Id = new UnitId(id), Class = kind, Type = type, Position = new Point(100, 100), Stats = new StatList([new Stat(StatId.Life, Monster.FullLife)]) };

    [GoldenTheory]
    [InlineData(MonsterId.BoneArcher, true)]
    [InlineData(MonsterId.BurningDeadArcher, true)]
    [InlineData(MonsterId.DarkArcher, true)]
    [InlineData(MonsterId.BurningDeadMage2, true)]
    [InlineData(MonsterId.BurningDead, false)]
    [InlineData(MonsterId.Zombie, false)]
    [InlineData(MonsterId.Carver, false)]
    public void Archers_and_mages_shoot_and_those_that_swing_do_not(MonsterId kind, bool shoots) =>
        Assert.Equal(shoots, Asked().Shoots(Of(1, kind), AreaId.SewersLevel2Act2));

    [GoldenFact]
    public void A_few_that_only_shoot_are_walked_up_to_and_none_is_waited_for()
    {
        var (shooters, area) = (Asked(), AreaId.SewersLevel2Act2);
        var archer = Of(1, MonsterId.BurningDeadArcher);
        Assert.True(shooters.ToWalkUpTo(archer, [Of(2, MonsterId.BurningDeadArcher)], area));
        // Three or more, or a unique among them: not walked up to, and still not waited for.
        Monster[] many = [Of(2, MonsterId.BurningDeadArcher), Of(3, MonsterId.BurningDeadArcher)];
        Assert.False(shooters.ToWalkUpTo(archer, many, area));
        Assert.True(shooters.NoneComes(archer, many, area));
        Assert.False(shooters.ToWalkUpTo(archer, [Of(2, MonsterId.BurningDeadArcher, MonsterType.Unique)], area));
        // One who casts from close by goes up to any number: from where the character stands, they shoot and nothing gets back at them.
        Assert.True(shooters.ToWalkUpTo(archer, many, area, reach: 7));
        Assert.False(shooters.ToWalkUpTo(archer, many, area, reach: 15));
        // Also past one or two ordinary ones that swing, not past three, nor past a champion.
        Assert.True(shooters.ToWalkUpTo(archer, [Of(2, MonsterId.BurningDead), .. many], area, reach: 7));
        Assert.False(shooters.ToWalkUpTo(archer, [Of(2, MonsterId.BurningDead), Of(3, MonsterId.BurningDead), Of(4, MonsterId.BurningDead)], area, reach: 7));
        Assert.False(shooters.ToWalkUpTo(archer, [Of(2, MonsterId.BurningDead, MonsterType.Champion)], area, reach: 7));
        Assert.False(shooters.ToWalkUpTo(Of(5, MonsterId.BurningDead), many, area, reach: 7));
        // One that swings among them comes: a crowd as before, waited for.
        Assert.False(shooters.NoneComes(archer, [Of(2, MonsterId.BurningDead)], area));
        Assert.False(shooters.ToWalkUpTo(archer, [Of(2, MonsterId.BurningDead)], area));
    }
}
