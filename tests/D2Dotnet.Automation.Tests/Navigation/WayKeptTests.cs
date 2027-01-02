using D2Dotnet.Automation.Navigation;

namespace D2Dotnet.Automation.Tests.Navigation;

public sealed class WayKeptTests
{
    private static List<Point> Line(int x, int y, int dx, int dy, int steps) => [.. Enumerable.Range(0, steps).Select(i => new Point(x + i * dx, y + i * dy))];

    [Fact]
    public void Packs_beside_two_ways_send_the_character_from_one_to_the_other_a_few_times_only()
    {
        var way = new WayKept();
        var (left, right) = (Line(0, 0, -1, 0, 100), Line(0, 0, 1, 0, 100));
        var (on, changes) = (left, 0);
        for (var round = 0; round < 40; round++)
        {
            // (Whichever way they are on, the pack beside it makes the other 200 steps cheaper.)
            var other = ReferenceEquals(on, left) ? right : left;
            var taken = way.Choose(on, other, p => on.Contains(p) && p.X != 0 && Math.Abs(p.X) <= 20 ? 10 : 0);
            if (!ReferenceEquals(taken, on))
                (on, changes) = (other, changes + 1);
        }

        Assert.Equal(2, changes);
    }

    [Fact]
    public void The_next_walk_of_a_run_to_the_same_place_goes_on_with_what_the_last_kept_to()
    {
        var first = new WalkSession(new Point(50, 50), "Anya") { LastPath = Line(0, 0, 1, 0, 50) };
        var (next, elsewhere) = (new WalkSession(new Point(50, 50), "Anya"), new WalkSession(new Point(90, 50), "the stairs"));
        next.GoesOnFrom(first);
        elsewhere.GoesOnFrom(first);
        Assert.Same(first.Way, next.Way);
        Assert.Same(first.Met, next.Met);
        Assert.Same(first.LastPath, next.LastPath);
        Assert.NotSame(first.Way, elsewhere.Way);
        Assert.Null(elsewhere.LastPath);
    }

    [Fact]
    public void The_same_way_round_a_monster_is_taken_as_often_as_it_is_found()
    {
        var way = new WayKept();
        var onward = Line(0, 0, 1, 0, 100);
        var round = Line(0, 5, 1, 0, 100);
        for (var i = 0; i < 10; i++)
            Assert.Same(round, way.Choose(onward, round, _ => 0));
        Assert.Same(round, way.Choose(null, round, _ => 0));
        Assert.Null(way.Choose(onward, null, _ => 0));
    }
}
