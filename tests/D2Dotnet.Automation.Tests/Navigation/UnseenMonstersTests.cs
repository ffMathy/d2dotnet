using D2Dotnet.Automation.Navigation;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Navigation;

/// <summary>Which monsters of a level being cleared are still to be gone to (UnseenMonsters).</summary>
public sealed class UnseenMonstersTests
{
    private static readonly Point Far = new(300, 300);

    private static Monster Fallen(uint id, int x, int y) => new() { Id = new UnitId(id), Class = MonsterId.Fallen, Position = new Point(x, y) };

    [Fact]
    public void One_seen_dead_is_forgotten_and_one_out_of_sight_is_gone_to_where_it_was()
    {
        var unseen = new UnseenMonsters();
        Monster[] both = [Fallen(1, 100, 100), Fallen(2, 110, 100)];
        unseen.Look(new Point(90, 100), both, both);
        // The first is read dead; the second is out of the game's sight.
        unseen.Look(Far, [], [both[0]]);
        Assert.Equal(new UnitId(2), Assert.NotNull(unseen.Next(Far)).Id);
    }

    [Fact]
    public void A_pack_not_there_any_more_costs_one_walk_and_not_one_for_each()
    {
        var unseen = new UnseenMonsters();
        var pack = Enumerable.Range(1, 12).Select(i => Fallen((uint)i, 100 + i, 100)).ToList();
        unseen.Look(new Point(90, 100), pack, pack);
        unseen.Look(Far, [], []);
        Assert.Equal(12, unseen.Count);
        var (_, _, at) = Assert.NotNull(unseen.Next(Far));
        unseen.Look(at, [], []);
        Assert.Null(unseen.Next(at));
    }

    [Fact]
    public void One_left_alive_in_plain_sight_is_gone_to_twice_at_most()
    {
        var unseen = new UnseenMonsters();
        Monster[] one = [Fallen(1, 100, 100)];
        for (var go = 0; go < UnseenMonsters.MostGoes; go++)
        {
            unseen.Look(new Point(90, 100), one, one);
            Assert.NotNull(unseen.Next(new Point(90, 100)));
        }

        unseen.Look(new Point(90, 100), one, one);
        Assert.Null(unseen.Next(new Point(90, 100)));
    }
}
