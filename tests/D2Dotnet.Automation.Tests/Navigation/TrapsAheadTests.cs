using D2Dotnet.Automation.Navigation;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Navigation;

/// <summary>Whom a trapper throws their traps at before they are met: a pack by the way ahead, out of the fight's reach.</summary>
public sealed class TrapsAheadTests
{
    // (On to what was left of a pack at 8 % mana, not one trap standing; run4526 17:16:00, 30 December 2026.)
    [Theory]
    [InlineData(33, 414, 20, 5, true)]
    [InlineData(100, 414, 20, 5, false)]
    [InlineData(60, 60, 20, 5, false)] // all the character can have
    [InlineData(0, 414, 0, 5, false)]
    public void Another_round_waits_for_the_mana_of_all_its_traps(int mana, int most, int cost, int traps, bool waits) =>
        Assert.Equal(waits, TrapsAheadInterjection.IsShort(mana, most, cost, traps));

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

    // (A Pit Lord alone 17 off, its leader's pack of five behind it: run4499 07:15:33, 30 December 2026.)
    [Theory]
    [InlineData(17, true)]
    [InlineData(9, false)] // upon them: fought
    public void One_alone_before_a_pack_does_not_keep_the_traps_from_the_pack(int off, bool thrown)
    {
        Monster[] about = [At(9, off, 0), At(1, 32, 0), At(2, 35, 0), At(3, 38, 0)];
        Assert.Equal(thrown ? 1u : null, TrapsAheadInterjection.FirstOf(about, _ => true, new Point(0, 0), East)?.Id.Value);
    }

    // (Four Urdars had lost a third of their life to one round, and were walked up to: run4499 07:17:57, 30 December 2026.)
    [Fact]
    public void Those_who_lose_life_to_the_traps_are_thrown_at_again_wherever_they_stand()
    {
        Monster[] about = [At(1, 25, 25), At(2, 28, 25)];
        Assert.Empty(TrapsAheadInterjection.AllOf(about, _ => true, new Point(0, 0), East, new HashSet<UnitId>()));
        Assert.Equal(2u, Assert.Single(TrapsAheadInterjection.AllOf(about, _ => true, new Point(0, 0), East, new HashSet<UnitId> { new(2) })).Id.Value);
        // (Also where their resistance says they would lose nothing.)
        Assert.Equal(2u, Assert.Single(TrapsAheadInterjection.AllOf(about, _ => false, new Point(0, 0), East, new HashSet<UnitId> { new(2) })).Id.Value);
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
