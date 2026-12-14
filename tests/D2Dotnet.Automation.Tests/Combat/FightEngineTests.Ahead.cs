using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Automation.Tests.Session;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Combat;

// The Meteor aimed where several will be when it has fallen (2026-12-14: "it should account for the time the meteor will hit
// the ground, as well as the movement speed and direction of units").
public sealed partial class FightEngineTests
{
    private static (BlastForecast Forecast, Action<int, Monster[]> See) Watching()
    {
        var clock = new FakeClock();
        var motion = new MonsterMotionTracker(clock.Time);
        return (new BlastForecast(motion), (after, monsters) =>
        {
            clock.Fake.Advance(TimeSpan.FromMilliseconds(after));
            motion.Read(monsters);
        });
    }

    private static readonly TimeSpan Fall = SkillCooldowns.FallOf(SkillId.Meteor);

    [Fact]
    public void One_on_the_move_is_expected_where_its_speed_and_way_take_it()
    {
        var (forecast, see) = Watching();
        var foe = Foe(1, new Point(110, 120));
        see(0, [foe]);
        Assert.Null(forecast.PositionIn(foe, Fall, [])); // not watched yet
        foe = foe with { Position = new Point(112, 120) };
        see(500, [foe]); // 4 a second to the side
        Assert.Equal(new Point(122, 120), forecast.PositionIn(foe, Fall, [new Point(100, 100)]));
        see(500, [foe]); // it stopped
        Assert.Equal(new Point(112, 120), forecast.PositionIn(foe, Fall, []));
    }

    [Fact]
    public void One_that_comes_at_her_is_expected_to_stop_at_her()
    {
        var (forecast, see) = Watching();
        see(0, [Foe(1, new Point(110, 100))]);
        var foe = Foe(1, new Point(106, 100));
        see(500, [foe]); // 8 a second: 19 in the fall, and she is 6 away
        Assert.Equal(new Point(102, 100), forecast.PositionIn(foe, Fall, [new Point(100, 100)]));
        // Away from her, it goes on.
        see(500, [foe with { Position = new Point(110, 100) }]);
        Assert.True(forecast.PositionIn(foe with { Position = new Point(110, 100) }, Fall, [new Point(100, 100)])!.Value.X > 110);
    }

    [GoldenFact]
    public async Task A_Meteor_goes_where_three_will_be_as_it_falls_and_none_for_two()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.Roles.Her = Fiery(f, mana: 1000);
        var (blast, input, motion) = BlastOf(f);
        // Three walk the same way past her, 16 off, 4 a second: 10 further on when it lands.
        async Task<bool> Walk(int count)
        {
            motion.ForgetGame();
            for (var step = 0; step < 2; step++)
            {
                f.World.Monsters.Clear();
                for (var i = 0; i < count; i++)
                    f.World.Monsters.Add(Foe((uint)(i + 1), new Point(95 + 2 * step + i, 116)));
                motion.Read(f.World.Monsters);
                if (step == 0)
                    f.Clock.Fake.Advance(TimeSpan.FromMilliseconds(500));
            }

            return await blast.BeforeAttackAsync(f.Roles.Her);
        }

        Assert.False(await Walk(2));
        Assert.True(await Walk(3));
        Assert.Equal(1, input.RightClicks);
        Assert.Contains(f.Lines.Lines, l => l == "Meteor where 3 Zombie will be when it falls (3 of them on the move).");
        // None after it on the same spot while it falls, though the game would cast it.
        f.Clock.Fake.Advance(TimeSpan.FromSeconds(1.3));
        Assert.False(await Walk(3));
        // What came of it is told as it has landed.
        f.Clock.Fake.Advance(TimeSpan.FromSeconds(0.8));
        await blast.BeforeAttackAsync(f.Roles.Her);
        Assert.Contains(f.Lines.Lines, l => l.StartsWith("The blast came down: of 3 expected there ", StringComparison.Ordinal));
    }

    [GoldenFact]
    public void A_Meteor_falls_as_long_as_the_games_own_table_says()
    {
        var missiles = GoldenGame.Install!.Data.GetTable("missiles")!;
        var row = Enumerable.Range(0, missiles.RowCount).Single(r => missiles.GetString(r, "Missile") == "meteorcenter");
        Assert.Equal(TimeSpan.FromSeconds(missiles.GetInt32(row, "Range") / 25.0), Fall);
    }
}
