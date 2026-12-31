using D2Dotnet.Automation.Goals;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Goals;

/// <summary><see cref="DrainersInTheWay"/>: the second flight in one game from the same ones that burn their mana and takes no harm is the last.</summary>
public sealed class DrainersInTheWayTests
{
    private static readonly UnitId[] Drainers = [new(40)];

    private static DrainersInTheWay New() => new(null!, null!, null!, null!);

    [Fact]
    public void The_second_flight_from_them_out_of_one_level_in_one_game_is_the_last()
    {
        var way = New();
        Assert.False(way.Count(1, AreaId.FlayerDungeonLevel1, Drainers));
        Assert.False(way.Count(1, AreaId.FlayerDungeonLevel2, Drainers)); // (another level)
        Assert.True(way.Count(1, AreaId.FlayerDungeonLevel1, Drainers));
    }

    // (The Storm Casters of the Chaos Sanctuary, killed trip by trip: run4495 05:58:46-06:13:40, 30 December 2026.)
    [Theory]
    [InlineData(1, 4, true)]
    [InlineData(3, 4, true)] // two of four left, and two more
    [InlineData(4, 4, false)] // one left of four: they are being killed
    [InlineData(20, 4, false)] // others
    public void The_second_flight_is_the_last_only_with_most_of_the_same_ones_still_there(int first, int count, bool last)
    {
        var way = New();
        Assert.False(way.Count(1, AreaId.ChaosSanctuary, Ids(1, 4)));
        Assert.Equal(last, way.Count(1, AreaId.ChaosSanctuary, Ids(first, count)));
    }

    // (Home from the Venom Lords' blows, two Storm Casters among them: run4496 06:27:00, 30 December 2026.)
    [Theory]
    [InlineData(100, 2, 13, false)]
    [InlineData(0, 2, 13, true)] // the mana gone
    [InlineData(100, 2, 4, true)] // half of them such
    [InlineData(0, 0, 13, false)]
    public void A_flight_is_from_mana_burners_only_when_they_caused_it(int mana, int drainers, int about, bool theirs) =>
        Assert.Equal(theirs, DrainersInTheWay.Drove(mana, drainers, about));

    [Theory]
    [InlineData(4, 13, false)] // four Storm Casters among nine Doom Knights: run4512 10:54:33, 30 December 2026
    [InlineData(5, 8, true)]
    [InlineData(3, 6, true)]
    public void Those_nothing_hurts_drove_them_home_only_where_they_are_half_of_those_about(int unhurt, int about, bool theirs) =>
        Assert.Equal(theirs, DrainersInTheWay.MostOfThem(unhurt, about));

    // (The Palace Cellar's Dune Beasts: run4439 15:15:48-15:17:58, 29 December 2026.)
    [Theory]
    [InlineData(true, 2)]
    [InlineData(false, 3)] // the mercenary may kill some yet
    public void The_same_pack_none_of_their_skills_hurts_drives_them_home_so_often_and_no_more(bool mercenaryDead, int flights)
    {
        var way = New();
        way.Count(1, AreaId.PalaceCellarLevel1, []);
        for (var flight = 1; flight <= flights; flight++)
            Assert.Equal(flight == flights, way.CountPack(AreaId.PalaceCellarLevel1, Ids(1, 5), mercenaryDead));
        way.Count(2, AreaId.PalaceCellarLevel1, []); // (a new game: ids mean others there)
        Assert.False(way.CountPack(AreaId.PalaceCellarLevel1, Ids(1, 5), mercenaryDead));
    }

    [Fact]
    public void A_pack_that_is_being_killed_or_another_one_is_gone_back_to()
    {
        var way = New();
        way.Count(1, AreaId.MaggotLairLevel3, []);
        Assert.False(way.CountPack(AreaId.MaggotLairLevel3, Ids(1, 5), true));
        Assert.False(way.CountPack(AreaId.MaggotLairLevel3, Ids(4, 2), true)); // two left of them
        Assert.False(way.CountPack(AreaId.MaggotLairLevel3, Ids(10, 4), true)); // others
    }

    // (Immune to lightning, and at 29 % all the same: run4481 02:07:49, 30 December 2026.)
    [Theory]
    [InlineData(100, true)]
    [InlineData(85, true)]
    [InlineData(57, false)]
    public void One_worn_down_is_no_longer_one_their_skills_do_not_hurt(int life, bool untouched) =>
        Assert.Equal(untouched, DrainersInTheWay.HardlyTouched(new Monster { Id = new UnitId(1), Class = MonsterId.AbyssKnight, Stats = new StatList([new Stat(StatId.Life, life * Monster.FullLife / 100)]) }));

    // (Three Abyss Knights, one of them at 60 % after four flights in 70 s: run4479 01:25:07-01:26:07, 30 December 2026.)
    [Theory]
    [InlineData(3, 96, true)]
    [InlineData(3, 70, false)] // they are being worn down
    [InlineData(2, 100, false)] // too few to be a pack
    [InlineData(4, 96, false)] // the fourth gone at the last flight: killed or left behind
    public void A_pack_that_stands_as_it_did_at_the_third_flight_is_left_with_the_game(int about, int life, bool left)
    {
        var way = New();
        way.Count(1, AreaId.RiverOfFlame, []);
        Assert.False(way.CountStanding(AreaId.RiverOfFlame, Ids(1, about).ToDictionary(i => i, _ => 100)));
        Assert.False(way.CountStanding(AreaId.RiverOfFlame, Ids(1, about).ToDictionary(i => i, _ => 100)));
        Assert.Equal(left, way.CountStanding(AreaId.RiverOfFlame, Ids(1, Math.Min(about, 3)).ToDictionary(i => i, _ => life)));
    }

    // (The High Council's last three, one of them named: run4578 08:54:01, 31 December 2026.)
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void What_is_left_of_a_named_ones_pack_is_no_reason_for_a_new_game(bool leftOfNamed, bool left)
    {
        var way = New();
        way.Count(1, AreaId.Travincal, []);
        var near = Ids(1, 3).ToDictionary(i => i, _ => 100);
        Assert.False(way.CountStanding(AreaId.Travincal, near, leftOfNamed));
        Assert.False(way.CountStanding(AreaId.Travincal, near, leftOfNamed));
        Assert.Equal(left, way.CountStanding(AreaId.Travincal, near, leftOfNamed));
    }

    // (The High Council magic resistant, nine flights and none dead: run4579 08:56-09:03, 31 December 2026.)
    [Theory]
    [InlineData(95, false, true)]
    [InlineData(95, true, false)] // one of them has fallen: it gets on
    [InlineData(60, false, false)] // and so it does with the named one worn down
    public void A_named_monster_whose_pack_loses_nobody_is_left_for_another_draw_at_the_fourth_flight(int life, bool packThinned, bool left)
    {
        var way = New();
        for (var i = 0; i < 3; i++)
            Assert.False(way.CountNamed(new UnitId(7), 95, false));
        Assert.Equal(left, way.CountNamed(new UnitId(7), life, packThinned));
        way.ForgetGame();
        Assert.False(way.CountNamed(new UnitId(7), 95, false));
    }

    // (Two flights on one run past the Spider Forest, the second farther on: run4442 16:30:48-16:32:13, 29 December 2026.)
    [Theory]
    [InlineData(true, 60, false)]
    [InlineData(true, 20, true)] // no farther
    [InlineData(false, 60, true)] // fought through
    public void A_flight_from_farther_on_a_run_begins_the_count_anew(bool ranPast, int on, bool last)
    {
        var way = New();
        way.From(AreaId.SpiderForest, new Point(100, 100), ranPast);
        Assert.False(way.Count(1, AreaId.SpiderForest, Drainers));
        way.From(AreaId.SpiderForest, new Point(100 + on, 100), ranPast);
        Assert.Equal(last, way.Count(1, AreaId.SpiderForest, Drainers));
    }

    private static UnitId[] Ids(int first, int count) => [.. Enumerable.Range(first, count).Select(i => new UnitId((uint)i))];

    [Fact]
    public void A_flight_from_others_does_not_count_and_a_new_game_begins_anew()
    {
        var way = New();
        Assert.False(way.Count(1, AreaId.MaggotLairLevel1, []));
        Assert.False(way.Count(1, AreaId.MaggotLairLevel1, Drainers));
        Assert.False(way.Count(1, AreaId.MaggotLairLevel1, []));
        Assert.False(way.Count(2, AreaId.MaggotLairLevel1, Drainers));
        Assert.True(way.Count(2, AreaId.MaggotLairLevel1, Drainers));
    }
}
