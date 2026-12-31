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

    // (The wall and the door across the two ways of the Arreat Plateau, 56 apart: to and fro between them for four minutes; run4601 16:08:35, 31 December 2026.)
    [Fact]
    public void A_barricade_counts_for_every_walk_of_the_game_until_it_is_seen_gone()
    {
        var memory = new NavigationMemory();
        IEnumerable<int> Known(int at, params Monster[] seen) => memory.Barricades(ActId.Act5, new Point(at, 0), seen).Select(p => p.X).Order();
        Assert.Equal([0, 56], Known(-2, At(1, 0), At(2, 56)));
        // The one too far to be told of, from beside the other: still there.
        Assert.Equal([0, 56], Known(58, At(2, 56)));
        Assert.Empty(memory.Barricades(ActId.Act4, new Point(0, 0), []));
        // Broken, and nothing there where it stood.
        Assert.Equal([0], Known(30, At(1, 0)));
        memory.ForgetGame();
        Assert.Empty(Known(100));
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
