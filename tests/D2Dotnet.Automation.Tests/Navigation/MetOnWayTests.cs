using D2Dotnet.Automation.Navigation;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Navigation;

/// <summary>What a walk weighs its way by: the monsters met on it, not only those in sight from the step the character is on.</summary>
public sealed class MetOnWayTests
{
    private static Monster At(uint id, int x) => new() { Id = new UnitId(id), Position = new Point(x, 0) };

    // (The way at a fork of the Maggot Lair turned at each step, by who was within 40 from there; run4434 14:03:17, 29 December 2026.)
    [Fact]
    public void One_met_counts_on_from_a_step_back_and_one_not_met_yet_does_not()
    {
        var met = new MetOnWay();
        Assert.Equal([1u], met.Look(new Point(0, 0), [At(1, 38), At(2, 60)]).Select(m => m.Id.Value));
        Assert.Equal([1u], met.Look(new Point(-5, 0), [At(1, 38), At(2, 60)]).Select(m => m.Id.Value));
    }

    [Fact]
    public void One_met_counts_where_it_is_now_or_was_seen_last_and_no_more_once_dead()
    {
        var met = new MetOnWay();
        met.Look(new Point(0, 0), [At(1, 30)]);
        Assert.Equal(50, Assert.Single(met.Look(new Point(0, 0), [At(1, 50)])).Position.X);
        // Out of the game's sight: where it was.
        Assert.Equal(50, Assert.Single(met.Look(new Point(-100, 0), [])).Position.X);
        // Not there, in plain sight of where it stood: dead, or gone.
        Assert.Empty(met.Look(new Point(20, 0), []));
    }
}
