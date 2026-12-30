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

/// <summary>Which monsters the character stops for, by what the character is in the field for and what they are to them.</summary>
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
        _field.OnlyWorth = Engagement.IsPrize;
        Assert.Equal([false, false, true, true], Wanted());
        // (Their way there is a trip like any other; levelling that says nothing of worth fights all.)
        _walk.Travelling = true;
        Assert.Equal([false, false, false, false], Wanted());
        _walk.Travelling = false;
        _field.Clearing = true;
        Assert.Equal([false, false, true, true], Wanted());
        _field.OnlyWorth = null;
        Assert.Equal([true, true, true, true], Wanted());
        (_field.Clearing, _field.OnlyWorth, _field.Searching) = (false, null, true);
        Assert.Equal([false, false, false, false], Wanted());
    }

    // (Ten seconds of shooting at Abyss Knights from 19 off, 61 % of the character's life gone in 2 s, for three at the next landing; run4246 11:01:02, 27 December 2026.)
    [Theory]
    [InlineData(ThreatGrade.Danger, ThreatGrade.Deadly, true, true)]
    [InlineData(ThreatGrade.Danger, ThreatGrade.Danger, true, false)]
    [InlineData(ThreatGrade.Deadly, ThreatGrade.Deadly, true, false)]
    [InlineData(ThreatGrade.Danger, ThreatGrade.Deadly, false, false)]
    public void On_a_trip_a_landing_that_is_less_than_deadly_is_hopped_to_sooner_than_a_deadly_fight_is_fought(ThreatGrade landing, ThreatGrade fight, bool travelling, bool hops)
    {
        _walk.Travelling = travelling;
        Assert.Equal(hops, Over(fight).HopsOnSooner(_world.Player(), ThreatReport.None with { Grade = landing }, 40));
    }

    // (Ten of 26 Lancers at the next landing in the Frozen River, 1,934 % of the character's life foreseen for the fight: stood there and died; run4250 12:11:43, 27 December 2026.)
    [Theory]
    [InlineData(1.5, 19, false, true)]
    [InlineData(1.5, 4, false, false)] // not worth it
    [InlineData(1.5, 19, true, false)] // one blow there kills
    public void A_deadly_landing_is_hopped_to_only_when_the_fight_would_cost_several_times_more(double landing, double fight, bool oneBlow, bool hops)
    {
        _walk.Travelling = true;
        var engagement = new Engagement(new Costs(fight), _world.Queries(hurts: true), _field, _walk);
        Assert.Equal(hops, engagement.HopsOnSooner(_world.Player(), ThreatReport.None with { Grade = ThreatGrade.Deadly, LifeShare = landing, OneBlowKills = oneBlow }, 40));
    }

    // (The quests' own walks were no trips, and stopped for packs by their number alone; the same run.)
    [Fact]
    public void A_search_lasts_until_it_is_over_and_leaves_what_the_field_says_already()
    {
        using (_field.Search())
        {
            Assert.True(_field.Searching);
            using (_field.Search())
                Assert.True(_field.Searching);
            Assert.True(_field.Searching);
        }

        Assert.False(_field.Searching);
        _field.Clearing = true;
        using (_field.Search())
            Assert.False(_field.Searching);
    }

    private sealed class Costs(double share) : IThreatAssessment
    {
        public ThreatReport Assess(MainPlayer character, Point spot, IReadOnlyCollection<Monster> monsters, ThreatStay stay) => ThreatReport.None with { Grade = ThreatGrade.Deadly, LifeShare = share };

        public AreaThreat AssessArea(MainPlayer character, AreaId area) => new(ThreatReport.None, ThreatReport.None);
    }

    [GoldenFact]
    public void Levelling_where_the_rest_is_too_low_stops_for_champions_uniques_and_bosses_by_the_same_choice()
    {
        // (Any class: the Barbarian in the Nightmare Tower, whose monsters are some twenty levels under them, and at 30, where they are not.)
        var data = GoldenGame.Install!.Data;
        var acts = new ThreatAssessmentTests.Acts(Difficulty.Nightmare);
        var queries = new MonsterQueries(new NavWorld(() => null).Reader, data, acts, new Lazy<IHurtCheck>(() => throw new NotSupportedException()));
        var engagement = new Engagement(new Says(() => ThreatGrade.Harmless), queries, _field, _walk);
        var barbarian = ThreatAssessmentTests.Barbarian65(AreaId.TowerCellarLevel3);
        _field.Clearing = true;
        _field.OnlyWorth = engagement.WorthExperience(() => barbarian);
        bool[] Wanted() => [.. new[] { Of(MonsterType.Normal), Of(MonsterType.Champion), Of(MonsterType.Unique), Of(MonsterType.Normal) with { Class = MonsterId.Andariel } }.Select(engagement.IsWanted)];
        Assert.Equal([false, true, true, true], Wanted());
        barbarian = barbarian with { Stats = ThreatAssessmentTests.Stats((StatId.Level, 30)) };
        // (Asked afresh: a choice reads the character once for the moment, by the real clock.)
        _field.OnlyWorth = engagement.WorthExperience(() => barbarian);
        Assert.Equal([true, true, true, true], Wanted());
    }

    [Theory]
    [InlineData(ThreatGrade.Nuisance, 100, false)]
    [InlineData(ThreatGrade.Danger, 100, true)]
    [InlineData(ThreatGrade.Harmless, 50, true)]
    public void What_is_a_danger_is_fought_by_any_purpose_and_so_is_anything_when_the_character_is_hurt(ThreatGrade grade, int life, bool fought)
    {
        _walk.Travelling = true;
        _world.Life = life;
        Assert.Equal(fought, Over(grade).Choice(_world.Player(), 18)(Of(MonsterType.Normal)));
    }

    [Theory]
    [InlineData(true, true, false)] // on their way, one that heals as fast as it is hurt: passed by, whatever danger it is
    [InlineData(true, false, true)]
    [InlineData(false, true, true)] // where the monsters are what the character came for it is fought
    public void One_the_character_cannot_kill_in_good_time_holds_up_no_trip(bool travelling, bool beyond, bool fought)
    {
        _walk.Travelling = travelling;
        var engagement = new Engagement(new Says(() => ThreatGrade.Danger) { Beyond = beyond }, _world.Queries(hurts: true), _field, _walk);

        Assert.Equal(fought, engagement.Choice(_world.Player(), 18)(Of(MonsterType.Normal) with { Position = new Point(Here.X + 14, Here.Y) }));
        // (Upon them already, it is fought, whatever time it takes: run4488 03:23:41, 30 December 2026.)
        Assert.True(engagement.Choice(_world.Player(), 18)(Of(MonsterType.Normal)));
    }

    [Fact]
    public void A_pack_thinned_out_until_it_is_no_danger_is_left()
    {
        _field.OnlyWorth = Engagement.IsPrize;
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

    // On the way to something: a pack of the character's own level is fought by one on foot, not by one who hops past it, nor a pack far below
    // them, nor one or two alone.
    [GoldenTheory]
    [InlineData(51, 3, true, true)]
    [InlineData(51, 3, false, false)]
    [InlineData(51, 2, true, false)]
    [InlineData(80, 9, true, false)]
    public void A_pack_of_their_level_is_not_run_through_on_foot(int level, int count, bool onFoot, bool fought)
    {
        var nav = new NavWorld(() => null);
        var queries = new MonsterQueries(nav.Reader, GoldenGame.Install!.Data, new ThreatAssessmentTests.Acts(Difficulty.Nightmare), new Lazy<IHurtCheck>(() => throw new NotSupportedException()));
        var engagement = new Engagement(new Says(() => ThreatGrade.Harmless), queries, _field, _walk) { MeetsOnFoot = (_, _) => onFoot };
        var character = ThreatAssessmentTests.Barbarian65(AreaId.AncientsWay) with { Position = Here, Stats = ThreatAssessmentTests.Stats((StatId.Level, level), (StatId.Life, 900), (StatId.MaxLife, 900)) };
        for (var i = 0; i < count; i++)
            nav.Monsters.Add(ThreatAssessmentTests.One((uint)i + 1, MonsterId.DarkLancer2, new Point(Here.X + 8, Here.Y + i)) with { Stats = ThreatAssessmentTests.Stats((StatId.Life, 100)) });
        _walk.Travelling = true;
        Assert.Equal(fought, engagement.Choice(character, 18)(nav.Monsters[0]));
    }

    // Hunting gold: a pack somewhat below their level is fought too, as it follows them from chest to chest; not one far below, nor one the hunt passes by, nor by one who hops.
    // (Run4465 22:15:53-22:16:19, 29 December 2026.)
    [GoldenTheory]
    [InlineData(2, 3, true, true, true)]
    [InlineData(2, 2, true, true, false)]
    [InlineData(2, 3, false, true, false)]
    [InlineData(2, 3, true, false, false)]
    [InlineData(20, 9, true, true, false)]
    public void A_pack_near_their_level_is_fought_on_foot_in_a_hunt_for_gold(int above, int count, bool onFoot, bool fights, bool fought)
    {
        var nav = new NavWorld(() => null);
        var data = GoldenGame.Install!.Data;
        var queries = new MonsterQueries(nav.Reader, data, new ThreatAssessmentTests.Acts(Difficulty.Hell), new Lazy<IHurtCheck>(() => throw new NotSupportedException()));
        _field.OnlyWorth = Engagement.IsPrize;
        var engagement = new Engagement(new Says(() => ThreatGrade.Harmless), queries, _field, _walk) { MeetsOnFoot = (_, _) => onFoot, HuntFights = (_, _) => fights };
        var level = data.Levels.Find(AreaId.JailLevel1)!.MonsterLevelIn(Difficulty.Hell) + above;
        var character = ThreatAssessmentTests.Barbarian65(AreaId.JailLevel1) with { Position = Here, Stats = ThreatAssessmentTests.Stats((StatId.Level, level), (StatId.Life, 900), (StatId.MaxLife, 900)) };
        for (var i = 0; i < count; i++)
            nav.Monsters.Add(ThreatAssessmentTests.One((uint)i + 1, MonsterId.BoneArcher, new Point(Here.X + 8, Here.Y + i)) with { Stats = ThreatAssessmentTests.Stats((StatId.Life, 100)) });
        Assert.Equal(fought, engagement.Choice(character, 18)(nav.Monsters[0]));
    }

    // (The Storm Casters about the Grand Vizier of Chaos carry their fire enchantment, and were left alone as immune; run3871, 20:46:41.)
    [GoldenFact]
    public void An_enchantment_adds_to_its_uniques_resistance_not_to_the_minions_that_carry_it()
    {
        var queries = new MonsterQueries(new NavWorld(() => null).Reader, GoldenGame.Install!.Data, new ThreatAssessmentTests.Acts(Difficulty.Normal), new Lazy<IHurtCheck>(() => throw new NotSupportedException()));
        foreach (var (mod, resistance) in new[] { (MonsterMod.FireEnchanted, StatId.FireResist), (MonsterMod.LightningEnchanted, StatId.LightningResist), (MonsterMod.ColdEnchanted, StatId.ColdResist) })
        {
            var plain = ThreatAssessmentTests.One(7, MonsterId.StormCaster, Here);
            var own = queries.Resistance(plain, resistance);
            Assert.Equal(own + 75, queries.Resistance(plain with { Type = MonsterType.Unique, Mods = [(int)mod] }, resistance));
            Assert.Equal(own, queries.Resistance(plain with { Type = MonsterType.Minion, Mods = [(int)mod] }, resistance));
        }
    }

    // (A chest or an item beside which one is on its way to blow up is let lie until it is down: 279 of their 771 at 23:51:39.)
    [GoldenFact]
    public void One_on_the_run_to_blow_up_counts_from_farther_off()
    {
        var nav = new NavWorld(() => null);
        var queries = new MonsterQueries(nav.Reader, GoldenGame.Install!.Data, new ThreatAssessmentTests.Acts(Difficulty.Nightmare), new Lazy<IHurtCheck>(() => throw new NotSupportedException()));
        var engagement = new Engagement(ThreatAssessmentTests.Threat(Difficulty.Nightmare), queries, _field, _walk);
        var character = ThreatAssessmentTests.Sorceress65(AreaId.DuranceOfHateLevel2);
        Monster Doll(uint mode) => ThreatAssessmentTests.One(7, MonsterId.UndeadStygianDoll, new Point(Here.X + 22, Here.Y)) with { Mode = mode, Stats = ThreatAssessmentTests.Stats((StatId.Life, 100)) };
        nav.Monsters.Add(Doll(2));
        Assert.True(engagement.At(character, Here, 15, ThreatStay.Working).IsDanger);
        nav.Monsters.Clear();
        nav.Monsters.Add(Doll(1));
        Assert.False(engagement.At(character, Here, 15, ThreatStay.Working).IsDanger);
    }

    private static Monster Of(MonsterType type) => ThreatAssessmentTests.One(7, MonsterId.Zombie, Here) with { Type = type };

    /// <summary>A threat that is what the test says.</summary>
    internal sealed class Says(Func<ThreatGrade> grade, double metAtOnce = 0) : IThreatAssessment
    {
        public ThreatReport Assess(MainPlayer character, Point spot, IReadOnlyCollection<Monster> monsters, ThreatStay stay) => ThreatReport.None with { Grade = grade(), MetAtOnce = metAtOnce };

        public AreaThreat AssessArea(MainPlayer character, AreaId area) => new(ThreatReport.None with { Grade = grade() }, ThreatReport.None);

        public bool Beyond { get; init; }

        public bool IsBeyond(MainPlayer character, Monster monster) => Beyond;
    }
}
