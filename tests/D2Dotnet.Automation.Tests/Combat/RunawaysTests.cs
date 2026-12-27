using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Combat;

// "The bot should just not bother with targets that flee outside of the range, and ignore them (unless they come back)" (2026-12-14).
public sealed partial class FightEngineTests
{
    private sealed record Chase(Fixture F, MonsterMotionTracker Motion, Runaways Away, TargetBlacklist List, LetThemRun Rule)
    {
        // The monster is there some time after it was last looked at; what the rule says.
        public async Task<TacticResult> At(Monster monster, double seconds = 0.5)
        {
            F.Clock.Fake.Advance(TimeSpan.FromSeconds(seconds));
            F.World.Monsters.Clear();
            F.World.Monsters.Add(monster);
            Motion.Read(F.World.Monsters);
            return await Rule.TryAsync(F.Context(monster));
        }
    }

    private static Chase Chasing(CharacterClass who)
    {
        var f = new Fixture();
        f.Roles.Character = f.Roles.Character with { Class = who };
        var motion = new MonsterMotionTracker(f.Clock.Time);
        var away = new Runaways(f.Reader, f.Clock.Time);
        return new Chase(f, motion, away, new TargetBlacklist(f.Clock) { RanOff = away.Away, Beside = away.Beside, GoneAfter = away.GoneAfter }, new LetThemRun(away, motion, CharacterProfileProvider.Default));
    }

    [Theory]
    [InlineData(CharacterClass.Sorceress, 20)]
    [InlineData(CharacterClass.Barbarian, 10)]
    public async Task One_that_runs_out_of_their_reach_is_left_alone_until_it_is_back(CharacterClass who, int reach)
    {
        var chase = Chasing(who);
        var foe = Foe(1, new Point(100 + reach - 2, 100));
        Assert.Equal(TacticResult.Pass, await chase.At(foe));
        Assert.Equal(TacticVerdict.End, (await chase.At(foe with { Position = new Point(100 + reach + 5, 100) })).Verdict);
        Assert.True(chase.List.GivenUp(foe.Id));
        // It stands out there, or at the very edge: still left alone.
        await chase.At(foe with { Position = new Point(100 + reach - 1, 100) });
        Assert.True(chase.List.GivenUp(foe.Id));
        await chase.At(foe with { Position = new Point(100 + reach - 4, 100) });
        Assert.False(chase.List.GivenUp(foe.Id));
        // Back by their own steps counts as well.
        await chase.At(foe with { Position = new Point(100 + reach + 5, 100) });
        Assert.True(chase.List.GivenUp(foe.Id));
        chase.F.Roles.Character = chase.F.Roles.Character with { Position = new Point(112, 100) };
        chase.F.Clock.Fake.Advance(TimeSpan.FromSeconds(0.2));
        Assert.False(chase.List.GivenUp(foe.Id));
    }

    // (Baal's Council beside a Druid whose Tornado reaches 7, five seconds and not a cast: run4091 13:06:45-13:06:50, 25 December 2026.)
    [Theory]
    [InlineData(7)] // ran out of a Tornado's reach
    [InlineData(3)] // went round a pillar: half of it
    public async Task One_that_ran_from_a_short_reach_is_back_when_it_stands_beside_the_character(int reach)
    {
        var chase = Chasing(CharacterClass.Druid);
        var foe = Foe(1, new Point(112, 100));
        chase.Away.RanOff(foe.Id, reach);
        await chase.At(foe);
        Assert.True(chase.List.GivenUp(foe.Id));
        await chase.At(foe with { Position = new Point(105, 100) });
        Assert.False(chase.List.GivenUp(foe.Id));
    }

    [Fact]
    public async Task One_given_up_for_want_of_a_shot_is_fought_when_it_comes_up_to_the_character()
    {
        var chase = Chasing(CharacterClass.Druid);
        var (foe, unhurt) = (Foe(1, new Point(112, 100)), Foe(2, new Point(103, 100)));
        chase.List.GiveUpWithoutShot(foe.Id, TimeSpan.FromMinutes(1));
        chase.List.GiveUp(unhurt.Id, TimeSpan.FromMinutes(1));
        await chase.At(foe);
        Assert.True(chase.List.GivenUp(foe.Id));
        await chase.At(foe with { Position = new Point(103, 100) });
        Assert.False(chase.List.GivenUp(foe.Id));
        // One their casts did nothing to stays given up, wherever it stands.
        await chase.At(unhurt);
        Assert.True(chase.List.GivenUp(unhurt.Id));
    }

    [Fact]
    public async Task One_that_ran_is_fought_again_once_the_character_goes_after_it()
    {
        var chase = Chasing(CharacterClass.Sorceress);
        var foe = Foe(1, new Point(118, 100));
        await chase.At(foe);
        await chase.At(foe with { Position = new Point(125, 100) });
        chase.List.GiveUp(foe.Id, TimeSpan.FromMinutes(1));
        Assert.True(chase.List.GivenUp(foe.Id));
        chase.List.TakeUpAgain(foe.Id);
        Assert.False(chase.List.GivenUp(foe.Id));
    }

    [Fact]
    public async Task One_that_stands_far_off_or_comes_or_was_left_behind_by_them_is_fought()
    {
        var chase = Chasing(CharacterClass.Sorceress);
        var foe = Foe(1, new Point(130, 100));
        Assert.Equal(TacticResult.Pass, await chase.At(foe));
        Assert.Equal(TacticResult.Pass, await chase.At(foe));
        Assert.Equal(TacticResult.Pass, await chase.At(foe with { Position = new Point(125, 100) }));
        Assert.Equal(TacticResult.Pass, await chase.At(foe with { Position = new Point(115, 100) }));
        // The character hops out of the pack: it did not run.
        chase.F.Roles.Character = chase.F.Roles.Character with { Position = new Point(85, 100) };
        Assert.Equal(TacticResult.Pass, await chase.At(foe with { Position = new Point(115, 100) }));
        Assert.False(chase.List.GivenUp(foe.Id));
        // It wanders off far away, or the character hops from it and it strays a step: no runaway either.
        chase.F.Roles.Character = chase.F.Roles.Character with { Position = new Point(60, 100) };
        Assert.Equal(TacticResult.Pass, await chase.At(foe with { Position = new Point(116, 100) }));
        Assert.Equal(TacticResult.Pass, await chase.At(foe with { Position = new Point(118, 100) }));
        Assert.False(chase.List.GivenUp(foe.Id));
        chase.F.Roles.Character = chase.F.Roles.Character with { Position = new Point(85, 100) };
        // Running, seen so far off only: not run after at all.
        Assert.Equal(TacticResult.Pass, await chase.At(Foe(2, new Point(110, 100))));
        Assert.Equal(TacticVerdict.End, (await chase.At(Foe(2, new Point(114, 100)))).Verdict);
    }

    [Fact]
    public async Task A_boss_with_a_name_is_gone_after_wherever_they_run()
    {
        var chase = Chasing(CharacterClass.Sorceress);
        var boss = Foe(1, new Point(115, 100)) with { Type = MonsterType.SuperUnique };
        await chase.At(boss);
        Assert.Equal(TacticResult.Pass, await chase.At(boss with { Position = new Point(130, 100) }));
    }

    // (A Council member at 17 % that walked off was healed to 65 %: run4232 07:46:40, 27 December 2026.)
    [Theory]
    [InlineData(17, true)]
    [InlineData(80, false)]
    public async Task One_to_be_finished_before_the_others_heal_it_is_run_after(int life, bool after)
    {
        var chase = Chasing(CharacterClass.Sorceress);
        chase = chase with { Rule = new LetThemRun(chase.Away, chase.Motion, CharacterProfileProvider.Default) { Finished = m => m.LifePercent <= MonsterQueries.FinishFrom } };
        var member = Foe(1, new Point(118, 100)) with { Class = MonsterId.CouncilMember2, Type = MonsterType.Minion, Stats = new StatList([new Stat(StatId.Life, Monster.FullLife * life / 100)]) };
        await chase.At(member);
        Assert.Equal(after, await chase.At(member with { Position = new Point(125, 100) }) == TacticResult.Pass);
    }

    // (Blood Raven, a plain unique in memory: given up as "ran off" four times, run3894, 23 December 2026.)
    [Fact]
    public async Task A_boss_by_the_games_table_is_run_after_too()
    {
        var chase = Chasing(CharacterClass.Sorceress);
        chase = chase with { Rule = new LetThemRun(chase.Away, chase.Motion, CharacterProfileProvider.Default) { Boss = c => c == MonsterId.BloodRaven } };
        var boss = Foe(1, new Point(115, 100)) with { Type = MonsterType.Unique, Class = MonsterId.BloodRaven };
        await chase.At(boss);
        Assert.Equal(TacticResult.Pass, await chase.At(boss with { Position = new Point(130, 100) }));
        Assert.False(chase.List.GivenUp(boss.Id));
    }
}
