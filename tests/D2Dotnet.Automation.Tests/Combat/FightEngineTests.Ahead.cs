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
    public void One_that_comes_at_them_is_expected_to_stop_at_them()
    {
        var (forecast, see) = Watching();
        see(0, [Foe(1, new Point(110, 100))]);
        var foe = Foe(1, new Point(106, 100));
        see(500, [foe]); // 8 a second: 19 in the fall, and the character is 6 away
        Assert.Equal(new Point(102, 100), forecast.PositionIn(foe, Fall, [new Point(100, 100)]));
        // Away from them, it goes on.
        see(500, [foe with { Position = new Point(110, 100) }]);
        Assert.True(forecast.PositionIn(foe with { Position = new Point(110, 100) }, Fall, [new Point(100, 100)])!.Value.X > 110);
    }

    [GoldenFact]
    public async Task A_Meteor_goes_where_three_will_be_as_it_falls_and_none_for_two()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.Roles.Character = Fiery(f, mana: 1000);
        var (blast, input, motion) = BlastOf(f);
        // Three walk the same way past them, 16 off, 4 a second: 10 further on when it lands.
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

            return await blast.BeforeAttackAsync(f.Roles.Character);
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
        await blast.BeforeAttackAsync(f.Roles.Character);
        Assert.Contains(f.Lines.Lines, l => l.StartsWith("The blast came down: of 3 expected there ", StringComparison.Ordinal));
    }

    [GoldenFact]
    public void A_Meteor_falls_as_long_as_the_games_own_table_says()
    {
        var missiles = GoldenGame.Install!.Data.GetTable("missiles")!;
        var row = Enumerable.Range(0, missiles.RowCount).Single(r => missiles.GetString(r, "Missile") == "meteorcenter");
        Assert.Equal(TimeSpan.FromSeconds(missiles.GetInt32(row, "Range") / 25.0), Fall);
    }

    // ---- Blasts spread over those that stand, before the rest (2026-12-14) ----

    [GoldenFact]
    public async Task Each_that_stands_gets_a_blast_before_the_others_are_shot_unless_one_is_at_them()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.Roles.Character = Fiery(f, mana: 1000);
        var cooldowns = new SkillCooldowns(f.Clock.Time, () => f.Data.SkillTraits);
        var (blast, input, motion) = BlastOf(f, cooldowns);
        var (one, two) = (Foe(1, new Point(112, 90), MonsterId.FallenShaman), Foe(2, new Point(112, 110), MonsterId.FallenShaman));
        var (walker, close) = (Foe(3, new Point(114, 100)), Foe(4, new Point(104, 100)));
        async Task<bool> After(double seconds, params Monster[] about)
        {
            f.Clock.Fake.Advance(TimeSpan.FromSeconds(seconds));
            f.World.Monsters.Clear();
            f.World.Monsters.AddRange(about);
            motion.Read(about);
            return await blast.BeforeAttackAsync(f.Roles.Character);
        }

        Assert.False(await After(0, one, two, walker));
        Assert.False(await After(0.5, one, two, walker, close)); // one at them goes first
        Assert.True(await After(0.1, one, two, walker));
        // The first has one on its way: the other shaman next, then the rest, until it is down.
        var selector = new SummonersFirstSelector(f.Monsters) { Blasts = cooldowns };
        var first = cooldowns.SeenTo(one.Position) ? one : two;
        var other = first == one ? two : one;
        Assert.Equal(other, selector.Next(f.Roles.Character, Open(), [one, two, walker]));
        Assert.True(await After(1.25, one, two, walker));
        Assert.Equal(2, input.RightClicks);
        Assert.True(cooldowns.SeenTo(one.Position) && cooldowns.SeenTo(two.Position));
        Assert.Equal(walker, selector.Next(f.Roles.Character, Open(), [one, two, walker]));
        Assert.Equal(TacticResult.End("left for the others: a blast is on its way down on it"),
            await new SummonerPriority(f.Monsters, f.Blacklist) { Blasts = cooldowns }.TryAsync(f.Context(one)));
        // Not one that raises them and heals fast, though a blast falls on it: Baal's mummies (run4286 00:14:28, 28 December 2026).
        var mummy = Foe(6, one.Position, MonsterId.BaalSubjectMummy);
        Assert.Equal(mummy, selector.Next(f.Roles.Character, Open(), [mummy, walker]));
        Assert.Equal(TacticResult.Pass, await new SummonerPriority(f.Monsters, f.Blacklist) { Blasts = cooldowns }.TryAsync(f.Context(mummy)));
        // And one out of range is not left for one it falls on, back and forth between the two: walked to instead.
        // (A World Killer and a Strangler, run3870 19:48:42, 22 December 2026.)
        f.World.Monsters.Remove(walker);
        var away = f.Context(Foe(5, new Point(130, 100)));
        Assert.Equal(TacticResult.End("another in range"), await new Approach(f.Monsters, f.Roles.Heart, f.Fight, f.Movement, f.Reporter, 18).TryAsync(away));
        Assert.NotEqual(TacticResult.End("another in range"), await new Approach(f.Monsters, f.Roles.Heart, f.Fight, f.Movement, f.Reporter, 18) { Selector = selector }.TryAsync(away));
        f.World.Monsters.Add(walker);
        // Down on the first: it goes first again.
        f.Clock.Fake.Advance(TimeSpan.FromSeconds(1.2));
        Assert.Equal(first, selector.Next(f.Roles.Character, Open(), [one, two, walker]));
    }

    [GoldenTheory]
    [InlineData(SkillId.Meteor, true)]
    [InlineData(SkillId.Blizzard, true)]
    [InlineData(SkillId.FireBall, false)]
    [InlineData(SkillId.FireArrow, false)]
    public void Which_skills_come_down_on_their_spot_is_in_the_games_tables(SkillId skill, bool falls)
    {
        var cooldowns = new SkillCooldowns(TimeProvider.System, () => GoldenGame.Install!.Data.SkillTraits);
        Assert.Equal(falls, cooldowns.CoverOf(skill) > TimeSpan.Zero);
        if (skill == SkillId.Meteor)
            Assert.Equal(Fall, cooldowns.CoverOf(skill));
    }

    // ---- The shots led at one on the move (ShotLead) ----

    private static (ShotLead Lead, Func<Point, Monster> Walk) Leading(Fixture f)
    {
        var motion = new MonsterMotionTracker(f.Clock.Time);
        Monster? last = null;
        return (new ShotLead(() => GoldenGame.Install!.Data.SkillTraits, motion, f.Reader, null, f.Clock.Time, f.Lines), at =>
        {
            if (last is not null)
                f.Clock.Fake.Advance(TimeSpan.FromMilliseconds(500));
            last = Foe(1, at);
            f.World.Monsters.Clear();
            f.World.Monsters.Add(last);
            motion.Read(f.World.Monsters);
            return last;
        });
    }

    [GoldenTheory]
    [InlineData(SkillId.FireBall, CharacterClass.Sorceress)]
    [InlineData(SkillId.FireArrow, CharacterClass.Amazon)]
    [InlineData(SkillId.BoneSpear, CharacterClass.Necromancer)]
    [InlineData(SkillId.MiasmaBolt, CharacterClass.Warlock)]
    public void A_shot_at_one_walking_across_meets_it_where_both_are_at_the_same_moment(SkillId skill, CharacterClass who)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var character = f.Roles.Character with { Class = who };
        var (lead, walk) = Leading(f);
        walk(new Point(112, 94));
        var foe = walk(new Point(112, 97)); // 6 a second down, 12 in front of them at 100,100
        var aim = lead.For(character, foe, skill)!;
        Assert.Equal(112, aim.At.X);
        // Where the target is after the cast and the flight, and the missile got there in that flight.
        Assert.InRange(aim.At.Y - (97 + 6 * (aim.Release + aim.Flight).TotalSeconds), -0.6, 0.6);
        var velocity = GoldenGame.Install!.Data.SkillTraits.Find(skill)!.MissileVelocity;
        Assert.InRange(aim.Flight.TotalSeconds * velocity * ShotLead.SubtilesPerVelocity - character.Position.DistanceTo(aim.At), -1, 1);
    }

    [GoldenFact]
    public void No_lead_for_one_that_stands_comes_at_them_or_for_a_skill_that_flies_nowhere()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var (lead, walk) = Leading(f);
        Assert.Null(lead.For(f.Roles.Character, walk(new Point(115, 100)), SkillId.FireBall)); // not watched yet
        Assert.Null(lead.For(f.Roles.Character, walk(new Point(112, 100)), SkillId.FireBall)); // at them
        walk(new Point(112, 96));
        Assert.Null(lead.For(f.Roles.Character, walk(new Point(112, 98)), SkillId.Blizzard)); // falls where it is cast
        var stands = walk(new Point(112, 98));
        Assert.Null(lead.For(f.Roles.Character, stands, SkillId.FireBall));
    }

    [GoldenFact]
    public async Task The_burst_goes_at_the_ground_ahead_of_one_walking_across_and_at_the_unit_once_it_stands()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.Roles.Character = Fiery(f, mana: 1000);
        var aim = new FakeAim();
        var targeter = new FakeTargeter();
        var (attack, _) = AttackOf(f, aim, targeter);
        attack.Motion.Read([Foe(1, new Point(112, 94))]);
        f.Clock.Fake.Advance(TimeSpan.FromMilliseconds(500));
        var foe = Foe(1, new Point(112, 97), life: Monster.FullLife);
        f.World.Monsters.Add(foe);
        attack.Motion.Read([foe]);
        await attack.AttackAsync(f.Roles.Character, foe);
        Assert.True(aim.Aimed[0].Target.Y > 98, $"aimed at {aim.Aimed[0].Target}");
        Assert.Contains(f.Lines.Lines, l => l.Contains("led ahead of the Zombie", StringComparison.Ordinal));
        // It stands where it was through the burst: held as the unit again.
        Assert.Equal(new Point(112, 97), aim.Aimed[^1].Target);
        Assert.NotEmpty(targeter.Held);
    }
}
