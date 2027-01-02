using D2Dotnet.Automation.Combat;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Combat;

/// <summary><see cref="StandInVain"/>: the character stands beside monsters that nothing of theirs reaches only so long.</summary>
public sealed class StandInVainTests
{
    private static readonly DateTimeOffset Start = new(2027, 1, 2, 2, 25, 30, TimeSpan.Zero);

    private static Monster Foe(uint id, int life, MonsterType type = MonsterType.Normal) =>
        new() { Id = new UnitId(id), Class = MonsterId.SandMaggot, Position = new Point(100, 100), Type = type, Stats = new StatList([new Stat(StatId.Life, life * 256), new Stat(StatId.MaxLife, 100 * 256)]) };

    // So many looks, two seconds apart, each at the life given by the look's number.
    private static bool Stands(StandInVain vain, int looks, Func<int, Monster[]> beside, Func<int, uint>? experience = null, int from = 0) =>
        Enumerable.Range(from, looks).Select(i => vain.Look(Start.AddSeconds(2 * i), experience?.Invoke(i) ?? 5, beside(i))).ToList()[^1];

    // (The Maggot Lair's queue: run4644 02:25:30-02:28:18, 2 January 2027.)
    [Fact]
    public void Nobody_hurt_for_long_enough_says_to_leave_and_the_game_forgotten_begins_anew()
    {
        var vain = new StandInVain();
        Assert.False(Stands(vain, 15, _ => [Foe(1, 100), Foe(2, 24)]));
        Assert.Null(vain.Why);
        Assert.True(Stands(vain, 8, i => [Foe(1, 100), Foe(2, 24 + i % 3)], from: 15));
        Assert.NotNull(vain.Why);
        vain.ForgetGame();
        Assert.Null(vain.Why);
        Assert.False(Stands(vain, 10, _ => [Foe(1, 100)]));
    }

    [Fact]
    public void One_that_loses_life_or_dies_or_a_boss_or_nobody_beside_them_keeps_the_game()
    {
        Assert.False(Stands(new StandInVain(), 60, i => [Foe(1, 100 - i)])); // worn down slowly
        Assert.False(Stands(new StandInVain(), 60, _ => [Foe(1, 100)], i => (uint)(i / 10))); // one dies now and then
        Assert.False(Stands(new StandInVain(), 60, _ => [Foe(1, 100, MonsterType.SuperUnique)]));
        Assert.False(Stands(new StandInVain(), 60, i => i % 10 == 9 ? [Foe(1, 100)] : [])); // met in passing
        Assert.False(Stands(new StandInVain { KeepsGame = () => true }, 60, _ => [Foe(1, 100)]));
    }

    [Fact]
    public void A_hop_past_them_begins_the_count_anew()
    {
        var vain = new StandInVain();
        Assert.False(Stands(vain, 19, _ => [Foe(1, 100)]));
        vain.GotPast();
        Assert.False(Stands(vain, 19, _ => [Foe(1, 100)], from: 19));
    }

    // (Home and back to the same ones, three times: run4642 02:04:11-02:05:34, 2 January 2027.)
    [Fact]
    public void A_trip_to_town_does_not_begin_the_count_again()
    {
        var vain = new StandInVain();
        Assert.False(Stands(vain, 15, _ => [Foe(1, 100)]));
        Assert.True(Stands(vain, 10, _ => [Foe(1, 100)], from: 60));
    }
}
