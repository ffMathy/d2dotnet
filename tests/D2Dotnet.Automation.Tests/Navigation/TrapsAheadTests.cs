using D2Dotnet.Automation.Navigation;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Navigation;

/// <summary>Whom a trapper throws their traps at before they are met: a pack by the way ahead, out of the fight's reach.</summary>
public sealed class TrapsAheadTests
{
    private static readonly IReadOnlyList<Point> East = [.. Enumerable.Range(0, 80).Select(x => new Point(x, 0))];

    private static Monster At(uint id, int x, int y, MonsterType type = MonsterType.Normal) => new() { Id = new UnitId(id), Position = new Point(x, y), Type = type };

    // (Fifteen of 24 flights from the River of Flame came before one monster was dead: run4494, 30 December 2026.)
    [Theory]
    [InlineData(30, 4, true)]
    [InlineData(30, 25, false)] // beside the way: let be
    [InlineData(15, 4, false)] // near enough for the fight
    [InlineData(-30, 4, false)] // behind
    public void A_pack_by_the_way_ahead_is_thrown_at_before_it_is_met(int x, int y, bool thrown)
    {
        Monster[] pack = [At(1, x, y), At(2, x + 3, y), At(3, x + 6, y)];
        Assert.Equal(thrown ? 1u : null, TrapsAheadInterjection.FirstOf(pack, _ => true, new Point(0, 0), East)?.Id.Value);
    }

    [Theory]
    [InlineData(MonsterType.Normal, false)]
    [InlineData(MonsterType.Champion, true)]
    [InlineData(MonsterType.Unique, true)]
    public void One_alone_is_thrown_at_only_when_it_leads(MonsterType type, bool thrown) =>
        Assert.Equal(thrown, TrapsAheadInterjection.FirstOf([At(1, 30, 0, type)], _ => true, new Point(0, 0), East) is not null);

    [Fact]
    public void One_the_traps_do_nothing_to_is_not_what_they_are_thrown_for()
    {
        Monster[] pack = [At(1, 25, 0), At(2, 28, 0), At(3, 31, 0)];
        Assert.Equal(2u, TrapsAheadInterjection.FirstOf(pack, m => m.Id.Value != 1, new Point(0, 0), East)?.Id.Value);
        Assert.Null(TrapsAheadInterjection.FirstOf(pack, _ => false, new Point(0, 0), East));
    }
}
