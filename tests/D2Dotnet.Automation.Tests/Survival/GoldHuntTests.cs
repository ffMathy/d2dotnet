using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.Tests.Session;
using D2Dotnet.Game;
using Xunit;

namespace D2Dotnet.Automation.Tests.Survival;

/// <summary>A hunt for gold: its time, its tally, and how long magic items are worth their pick-up.</summary>
public class GoldHuntTests
{
    private readonly FakeClock _clock = new();

    [Fact]
    public void Each_second_goes_to_the_innermost_thing_done()
    {
        var hunt = new GoldHunt(_clock);
        hunt.BeginRound();
        Pass(10);
        using (hunt.Doing(HuntWork.Chests))
        {
            Pass(5);
            using (hunt.Doing(HuntWork.Fighting))
                Pass(20);
            Pass(1);
        }

        using (hunt.Doing(HuntWork.Town))
            Pass(24);
        hunt.Opened();
        hunt.Seen([Of(1, MonsterType.Normal), Of(2, MonsterType.Minion), Of(3, MonsterType.Champion)]);
        hunt.Seen([Of(1, MonsterType.Normal), Of(4, MonsterType.Normal)]);
        var leader = Of(6, MonsterType.Unique);
        hunt.SeenLeaders([Of(3, MonsterType.Champion), leader, Of(4, MonsterType.Normal)]);
        hunt.Killed(Of(3, MonsterType.Champion));
        hunt.Killed(Of(2, MonsterType.Minion));
        hunt.Killed(Of(5, MonsterType.SuperUnique));
        hunt.EndRound();
        Assert.Equal($"{6_000:N0} gold in {1.0:F1} minutes, {6_000:N0} a minute: 1 champions, 1 uniques and 1 chests taken, 1 others killed and 2 passed by, champions and uniques seen and left: 1 {leader.Class}; "
                     + "20 s fighting, 0 s picking up, 6 s at chests, 24 s in town, 10 s on the way.", hunt.Summary(6_000));
    }

    // (Bone Archers in the Jail in Hell, gone after first in each new game and out of it again: 12 hunts of 31, 27 December 2026.)
    [Fact]
    public void A_kind_that_drove_the_character_out_twice_is_let_be_until_one_of_its_leaders_falls()
    {
        var hunt = new GoldHunt(_clock);
        var archer = Of(1, MonsterType.Champion);
        void DrivenOut()
        {
            hunt.BeginRound();
            using (hunt.Fight(archer))
                Pass(30);
            Pass(5);
            hunt.BrokenOff();
            hunt.EndRound();
        }

        DrivenOut();
        Assert.False(hunt.LetsBe(archer.Class));
        hunt.BeginRound();
        using (hunt.Fight(archer))
            Pass(5);
        Pass(60);
        Assert.Null(hunt.BrokenOff()); // home long after the fight: not its doing
        hunt.EndRound();
        DrivenOut();
        Assert.True(hunt.LetsBe(archer.Class));
        hunt.BeginRound();
        hunt.Killed(archer);
        Assert.False(hunt.LetsBe(archer.Class));
        DrivenOut();
        DrivenOut();
        Pass(61 * 60);
        Assert.False(hunt.LetsBe(archer.Class)); // an hour later the character may well be stronger
    }

    // (Pitspawn Fouldog's pack, whom the traps do nothing to: the mercenary dead there for 1,960 gold; run4464 22:07:28-22:08:10, 29 December 2026.)
    [Fact]
    public void Those_the_character_scarcely_hurts_are_passed_by_while_a_hunt_is_on()
    {
        var (hurt, unhurt) = (Of(1, MonsterType.Champion), Of(2, MonsterType.Champion));
        var hunt = new GoldHunt(_clock) { LittleHurt = (_, m) => m.Id == unhurt.Id };
        var me = FakeGame.Alive(AreaId.JailLevel1);
        Assert.False(hunt.PassesBy(me, unhurt)); // no hunt on
        hunt.BeginRound();
        Assert.True(hunt.PassesBy(me, unhurt));
        Assert.False(hunt.PassesBy(me, hurt));
    }

    [Fact]
    public void Magic_items_are_left_after_the_first_part_of_the_hunt_and_while_the_bag_is_nearly_full()
    {
        var hunt = new GoldHunt(_clock);
        Assert.Null(hunt.WhyNoMagic(false)); // (no hunt)
        hunt.BeginRound();
        Assert.Null(hunt.WhyNoMagic(true));
        Assert.Equal("the bag is nearly full", hunt.WhyNoMagic(false));
        Pass(10 * 60);
        hunt.EndRound();
        Pass(60 * 60); // (what is done between the rounds is no hunt)
        hunt.BeginRound();
        Assert.Null(hunt.WhyNoMagic(true));
        Pass(5 * 60);
        Assert.Equal("15 minutes into the hunt", hunt.WhyNoMagic(true));
        // The gold is there: the next hunt starts with them again.
        hunt.EndRound();
        hunt.Done();
        hunt.BeginRound();
        Assert.Null(hunt.WhyNoMagic(true));
    }

    // (The bag full two minutes into a hunt in Hell's Jail, magic items left for the twelve after it: run4391 00:14:22, 29 December 2026.)
    [Theory]
    [InlineData(Difficulty.Normal, false)]
    [InlineData(Difficulty.Nightmare, false)]
    [InlineData(Difficulty.Hell, true)]
    public void In_Hell_a_magic_item_is_worth_the_trip_home_it_takes(Difficulty difficulty, bool taken)
    {
        var hunt = new GoldHunt(_clock) { Difficulty = () => difficulty };
        hunt.BeginRound();
        Assert.Equal(taken, hunt.WhyNoMagic(false) is null);
        Pass(15 * 60);
        Assert.NotNull(hunt.WhyNoMagic(false)); // (not all hunt long, there either)
    }

    private void Pass(double seconds) => _clock.Fake.Advance(TimeSpan.FromSeconds(seconds));

    private static Monster Of(uint id, MonsterType type) => new() { Id = new UnitId(id), Class = MonsterId.Zombie, Type = type };
}
