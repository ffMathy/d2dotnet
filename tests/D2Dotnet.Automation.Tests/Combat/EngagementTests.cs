using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Automation.Tests.Movement;
using D2Dotnet.Automation.Tests.Navigation;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace D2Dotnet.Automation.Tests.Combat;

/// <summary>Which monsters she stops for, by what she is in the field for and what they are to her.</summary>
public class EngagementTests
{
    private static readonly Point Here = new(100, 100);

    private readonly FieldMode _field = new();
    private readonly WalkErrands _walk = new();
    private readonly MoveWorld _world = new();

    private Engagement Over(ThreatGrade grade) => new(new Says(() => grade), _world.Queries(hurts: true), _field, _walk);

    [Fact]
    public void Levelling_fights_all_a_trip_none_and_a_hunt_for_gold_the_leaders()
    {
        var engagement = Over(ThreatGrade.Harmless);
        Monster normal = Of(MonsterType.Normal), minion = Of(MonsterType.Minion), champion = Of(MonsterType.Champion), unique = Of(MonsterType.Unique);
        bool[] Wanted() => [.. new[] { normal, minion, champion, unique }.Select(engagement.Choice(_world.Player(), 18))];

        Assert.Equal(FieldPurpose.Monsters, engagement.Purpose);
        Assert.Equal([true, true, true, true], Wanted());
        _field.PrizesOnly = true;
        Assert.Equal([false, false, true, true], Wanted());
        // (Her way there is a trip like any other, and levelling comes before both.)
        _walk.Travelling = true;
        Assert.Equal([false, false, false, false], Wanted());
        _walk.Travelling = false;
        _field.Clearing = true;
        Assert.Equal([true, true, true, true], Wanted());
        (_field.Clearing, _field.PrizesOnly, _field.Searching) = (false, false, true);
        Assert.Equal([false, false, false, false], Wanted());
    }

    [Theory]
    [InlineData(ThreatGrade.Nuisance, 100, false)]
    [InlineData(ThreatGrade.Danger, 100, true)]
    [InlineData(ThreatGrade.Harmless, 50, true)]
    public void What_is_a_danger_is_fought_by_any_purpose_and_so_is_anything_when_she_is_hurt(ThreatGrade grade, int life, bool fought)
    {
        _walk.Travelling = true;
        _world.Life = life;
        Assert.Equal(fought, Over(grade).Choice(_world.Player(), 18)(Of(MonsterType.Normal)));
    }

    [Fact]
    public void A_pack_thinned_out_until_it_is_no_danger_is_left()
    {
        _field.PrizesOnly = true;
        var time = new FakeTimeProvider();
        var grade = ThreatGrade.Danger;
        var choice = new Engagement(new Says(() => grade), _world.Queries(hurts: true), _field, _walk).Choosing(_world.Player, 18, time);
        Assert.True(choice(Of(MonsterType.Normal)));
        grade = ThreatGrade.Nuisance;
        time.Advance(TimeSpan.FromMilliseconds(300));
        Assert.False(choice(Of(MonsterType.Normal)));
        Assert.True(choice(Of(MonsterType.Champion)));
    }

    [GoldenFact]
    public void The_landing_among_the_towers_packs_is_made_at_65_and_fought_for_at_12()
    {
        // (Run 2697, Tower Cellar 3: "14 monsters where the next teleport lands: fighting them from here first", 23.6 s of it.)
        var pack = ThreatAssessmentTests.Pack(14, 8, MonsterId.DarkArcher, MonsterId.Devilkin);
        var engagement = new Engagement(ThreatAssessmentTests.Threat(Difficulty.Nightmare), _world.Queries(hurts: true), _field, _walk);
        Assert.False(engagement.Landing(ThreatAssessmentTests.Sorceress65(AreaId.TowerCellarLevel3), [Here], pack, ends: false).IsDanger);
        Assert.False(engagement.Landing(ThreatAssessmentTests.Barbarian65(AreaId.TowerCellarLevel3), [Here], pack, ends: true).IsDanger);
        Assert.True(engagement.Landing(ThreatAssessmentTests.Sorceress12(AreaId.TowerCellarLevel3), [Here], pack, ends: false).IsDanger);
        // (Those far from the landing are no part of it.)
        Assert.Equal(ThreatGrade.Harmless, engagement.Landing(ThreatAssessmentTests.Sorceress12(AreaId.TowerCellarLevel3), [new Point(150, 100)], pack, ends: false).Grade);
    }

    private static Monster Of(MonsterType type) => ThreatAssessmentTests.One(7, MonsterId.Zombie, Here) with { Type = type };

    /// <summary>A threat that is what the test says.</summary>
    internal sealed class Says(Func<ThreatGrade> grade) : IThreatAssessment
    {
        public ThreatReport Assess(MainPlayer her, Point spot, IReadOnlyCollection<Monster> monsters, ThreatStay stay) => ThreatReport.None with { Grade = grade() };

        public AreaThreat AssessArea(MainPlayer her, AreaId area) => new(ThreatReport.None with { Grade = grade() }, ThreatReport.None);
    }
}
