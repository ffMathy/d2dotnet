using D2Dotnet.Automation.Goals;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Goals;

/// <summary><see cref="DrainersInTheWay"/>: the second flight in one game from what burns their mana and takes no harm is the last.</summary>
public sealed class DrainersInTheWayTests
{
    private static readonly MonsterId[] Drainers = [MonsterId.DarkShape];

    private static DrainersInTheWay New() => new(null!, null!, null!, null!);

    [Fact]
    public void The_second_flight_from_them_out_of_one_level_in_one_game_is_the_last()
    {
        var way = New();
        Assert.False(way.Count(1, AreaId.FlayerDungeonLevel1, Drainers));
        Assert.False(way.Count(1, AreaId.FlayerDungeonLevel2, Drainers)); // (another level)
        Assert.True(way.Count(1, AreaId.FlayerDungeonLevel1, Drainers));
    }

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
