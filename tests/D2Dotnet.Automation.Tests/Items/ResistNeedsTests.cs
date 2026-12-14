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
            var needs = new ResistNeeds(Data, ThreatAssessmentTests.Threat(Difficulty.Nightmare), new ThreatAssessmentTests.Acts(Difficulty.Nightmare));
            var seen = new List<ResistWorth>();
            foreach (var town in new[] { AreaId.RogueEncampment, AreaId.LutGholein, AreaId.KurastDocks, AreaId.PandemoniumFortress, AreaId.Harrogath })
            {
                var worth = needs.For(her with { Area = town });
                output.WriteLine($"{her.Class} {town}: {worth}");
                Assert.InRange(worth.Sum, ResistWorth.Usual.Sum - 0.05, ResistWorth.Usual.Sum + 0.05);
                Assert.True(worth.Fire >= 0.6 && worth.Cold >= 0.6 && worth.Lightning >= 0.6 && worth.Poison >= 0.3);
                // (Other gear on, the same answer.)
                var bare = her with { Area = town, Stats = new StatList(her.Stats.Where(s => s.Id is not (StatId.FireResist or StatId.ColdResist))) };
                Assert.Equal(worth, new ResistNeeds(Data, ThreatAssessmentTests.Threat(Difficulty.Nightmare), new ThreatAssessmentTests.Acts(Difficulty.Nightmare)).For(bare));
                seen.Add(worth);
            }

            Assert.True(seen.Distinct().Count() > 1);
            // Diablo's act burns: the fire of its demons before its cold.
            Assert.True(seen[3].Fire > seen[3].Cold);
        }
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
