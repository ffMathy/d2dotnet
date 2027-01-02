using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.Tests.Movement;
using D2Dotnet.Automation.Tests.Session;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Navigation;

/// <summary>A way into a level is a landing: what stands round it is judged before the character goes to it, and fought from where the character is.</summary>
public sealed class GuardedWayInTests
{
    // (The council by the stairs to the Durance of Hate, 2026-12-14, 19:22:39.)
    [Theory]
    [InlineData(0, ThreatGrade.Danger, 0)] // no more than a danger: taken as before
    [InlineData(2, ThreatGrade.Harmless, 2)] // dead after two fights
    [InlineData(99, ThreatGrade.Deadly, 4)] // still there: the caller takes another place
    public async Task What_guards_it_is_fought_from_where_the_character_stands_first(int deadlyFor, ThreatGrade left, int fights)
    {
        var (world, errands) = (new MoveWorld(), new WalkErrands());
        var fought = 0;
        errands.OnFight = _ => fought++;
        var judge = new Judge(() => fought < deadlyFor ? ThreatGrade.Deadly : left);
        var around = new AroundClearer(errands, world.Heart, new Lazy<IFieldUpkeep>(world), world.Monsters, RecordingBus.Over(errands))
        {
            Engagement = new Engagement(judge, world.Monsters, new FieldMode(), errands),
        };
        var stairs = new Point(world.At.X + 20, world.At.Y);
        Assert.Equal(left, (await around.ClearWayInAsync(stairs)).Grade);
        Assert.Equal(fights, fought);
        Assert.All(judge.Asked, a => Assert.Equal((stairs, ThreatStay.Passing), a));
    }

    // (The High Council by the Durance's stairs, run for at full life and fought instead: run4362 17:15:30-42, 28 December 2026.)
    // (Ten bats by the sewers' stairs, run into and out of the game three times; run4576 07:57:02, 31 December 2026.)
    [Theory]
    [InlineData(true, 5, 4)]
    [InlineData(false, 5, 0)]
    [InlineData(false, 10, 4)] // a crowd fills it: fought first
    public async Task On_a_journey_without_a_fight_one_who_walks_goes_past_what_guards_it_but_not_into_a_crowd(bool fight, int guards, int fights)
    {
        var (world, errands) = (new MoveWorld { Enemy = false }, new WalkErrands());
        for (var i = 0; i < guards; i++)
            world.More.Add(new Monster { Id = new UnitId((uint)(500 + i)), Class = MonsterId.Zombie, Position = new Point(world.At.X + 20 + i % 5, world.At.Y + i / 5), Stats = new StatList([new Stat(StatId.Life, Monster.FullLife)]) });
        var fought = 0;
        errands.OnFight = _ => fought++;
        var around = new AroundClearer(errands, world.Heart, new Lazy<IFieldUpkeep>(world), world.Monsters, RecordingBus.Over(errands))
        {
            Engagement = new Engagement(new Judge(() => ThreatGrade.Deadly), world.Monsters, new FieldMode(), errands),
        };
        Assert.Equal(ThreatGrade.Deadly, (await around.ClearWayInAsync(new Point(world.At.X + 20, world.At.Y), fight, CancellationToken.None)).Grade);
        Assert.Equal(fights, fought);
    }

    internal sealed class Judge(Func<ThreatGrade> grade) : IThreatAssessment
    {
        public List<(Point, ThreatStay)> Asked { get; } = [];

        public ThreatReport Assess(MainPlayer character, Point spot, IReadOnlyCollection<Monster> monsters, ThreatStay stay)
        {
            Asked.Add((spot, stay));
            return new ThreatReport(grade(), 1, 1, 1, "the council");
        }

        public AreaThreat AssessArea(MainPlayer character, AreaId area) => new(ThreatReport.None, ThreatReport.None);
    }
}
