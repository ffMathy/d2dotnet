using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Tests.Combat;
using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Data;
using D2Dotnet.Game;
using Xunit.Abstractions;

namespace D2Dotnet.Automation.Tests.Items;

/// <summary>Which resistance is worth more, by what the act's monsters do to her.</summary>
public sealed class ResistNeedsTests(ITestOutputHelper output)
{
    private static GameDatabase Data => GoldenGame.Install!.Data;

    [GoldenFact]
    public void What_an_act_hurts_with_is_worth_more_there_whatever_the_class_and_the_gear()
    {
        foreach (var her in new[] { ThreatAssessmentTests.Sorceress65(AreaId.Harrogath), ThreatAssessmentTests.Barbarian65(AreaId.Harrogath) })
        {
            var needs = Needs();
            var seen = new List<ResistWorth>();
            foreach (var town in new[] { AreaId.RogueEncampment, AreaId.LutGholein, AreaId.KurastDocks, AreaId.PandemoniumFortress, AreaId.Harrogath })
            {
                var worth = needs.For(her with { Area = town });
                output.WriteLine($"{her.Class} {town}: {worth}");
                Assert.InRange(worth.Sum, ResistWorth.Usual.Sum - 0.05, ResistWorth.Usual.Sum + 0.05);
                Assert.True(worth.Fire >= 0.6 && worth.Cold >= 0.6 && worth.Lightning >= 0.6 && worth.Poison >= 0.3);
                // (Other gear on, the same answer.)
                var bare = her with { Area = town, Stats = new StatList(her.Stats.Where(s => s.Id is not (StatId.FireResist or StatId.ColdResist))) };
                Assert.Equal(worth, Needs().For(bare));
                seen.Add(worth);
            }

            Assert.True(seen.Distinct().Count() > 1);
            // Diablo's act burns: the fire of its demons before its cold.
            Assert.True(seen[3].Fire > seen[3].Cold);
        }
    }

    private static ResistNeeds Needs(TaskScheduler? scheduler = null) =>
        new(Data, ThreatAssessmentTests.Threat(Difficulty.Nightmare), new ThreatAssessmentTests.Acts(Difficulty.Nightmare)) { Scheduler = scheduler ?? new Held(atOnce: true) };

    // What is worked out beside her play, done where the test says.
    private sealed class Held(bool atOnce) : TaskScheduler
    {
        public List<Task> Waiting { get; } = [];

        public void Run() => Waiting.ForEach(t => TryExecuteTask(t));

        protected override void QueueTask(Task task)
        {
            if (atOnce)
                TryExecuteTask(task);
            else
                Waiting.Add(task);
        }

        protected override bool TryExecuteTaskInline(Task task, bool taskWasPreviouslyQueued) => false;

        protected override IEnumerable<Task>? GetScheduledTasks() => Waiting;
    }

    // (Run 2707, 17:51:05: five seconds by the stash while a whole act's packs were weighed.)
    [GoldenFact]
    public void She_does_not_wait_for_it()
    {
        var beside = new Held(atOnce: false);
        var needs = Needs(beside);
        var her = ThreatAssessmentTests.Barbarian65(AreaId.PandemoniumFortress);
        Assert.Equal(ResistWorth.Usual, needs.For(her));
        Assert.Equal(ResistWorth.Usual, needs.For(her));
        Assert.Single(beside.Waiting);
        beside.Run();
        var worth = needs.For(her);
        Assert.Equal(Needs().For(her), worth);
        Assert.NotEqual(ResistWorth.Usual, worth);
        // (The next act: the last one's until its own is known.)
        Assert.Equal(worth, needs.For(her with { Area = AreaId.Harrogath }));
    }

    [GoldenFact]
    public void The_better_shield_is_the_one_against_what_is_ahead()
    {
        var gear = GearEvaluator.FromProfiles(Data, D2Dotnet.Automation.Characters.CharacterProfileProvider.Default);
        var her = ThreatAssessmentTests.Sorceress65(AreaId.Harrogath) with { BaseStats = new StatList([new Stat(StatId.Level, 65), new Stat(StatId.Strength, 120), new Stat(StatId.Dexterity, 60)]) };
        Item Shield(uint id, StatId resist, int by) => new()
        {
            Id = new UnitId(id), Class = Data.FindItem("tow")!.Id, Info = Data.FindItem("tow"), Quality = ItemQuality.Magic, IsIdentified = true, Location = ItemLocation.Inventory,
            Stats = new StatList([new Stat(resist, by)]),
        };
        var (fire, cold) = (Shield(1, StatId.FireResist, 30), Shield(2, StatId.ColdResist, 33));
        Assert.True(gear.Gain(cold, her, []) > gear.Gain(fire, her, []));
        gear.ResistWorthOf = _ => new ResistWorth(2, 0.6, 1, 0.6);
        Assert.True(gear.Gain(fire, her, []) > gear.Gain(cold, her, []));
    }
}
