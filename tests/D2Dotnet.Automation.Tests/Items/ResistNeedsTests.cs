using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Tests.Combat;
using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Data;
using D2Dotnet.Game;
using Xunit.Abstractions;

namespace D2Dotnet.Automation.Tests.Items;

/// <summary>Which resistance is worth more, by what the act's monsters do to them.</summary>
public sealed class ResistNeedsTests(ITestOutputHelper output)
{
    private static GameDatabase Data => GoldenGame.Install!.Data;

    [GoldenFact]
    public void What_an_act_hurts_with_is_worth_more_there_whatever_the_class_and_the_gear()
    {
        foreach (var character in new[] { ThreatAssessmentTests.Sorceress65(AreaId.Harrogath), ThreatAssessmentTests.Barbarian65(AreaId.Harrogath) })
        {
            var needs = Needs();
            var seen = new List<ResistWorth>();
            foreach (var town in new[] { AreaId.RogueEncampment, AreaId.LutGholein, AreaId.KurastDocks, AreaId.PandemoniumFortress, AreaId.Harrogath })
            {
                var worth = needs.For(character with { Area = town });
                output.WriteLine($"{character.Class} {town}: {worth}");
                Assert.True(worth.Sum >= ResistWorth.Usual.Sum - 0.05);
                Assert.True(worth.Fire >= 0.6 && worth.Cold >= 0.6 && worth.Lightning >= 0.6 && worth.Poison >= 0.3);
                // (Other gear on, the same answer.)
                var bare = character with { Area = town, Stats = new StatList(character.Stats.Where(s => s.Id is not (StatId.FireResist or StatId.ColdResist))) };
                Assert.Equal(worth, Needs().For(bare));
                seen.Add(worth);
            }

            Assert.True(seen.Distinct().Count() > 1);
            // Diablo's act burns: the fire of its demons before its cold.
            Assert.True(seen[3].Fire > seen[3].Cold);
        }
    }

    // (A belt with 20 of fire stayed in the stash for 58 life, with 45 % fire resistance among Venom Lords: run4467, 29 December 2026.)
    [GoldenTheory]
    [InlineData(CharacterClass.Assassin)]
    [InlineData(CharacterClass.Barbarian)]
    public void Fire_among_demons_that_breathe_it_is_worth_the_life_it_spares(CharacterClass characterClass)
    {
        var character = ThreatAssessmentTests.Barbarian65(AreaId.PandemoniumFortress) with { Class = characterClass };
        ResistWorth With(int life) => new ResistNeeds(Data, ThreatAssessmentTests.Threat(Difficulty.Hell), new ThreatAssessmentTests.Acts(Difficulty.Hell)) { Scheduler = new BesideOwnPlay() }
            .For(character with { BaseStats = new StatList([new Stat(StatId.MaxLife, life)]) });
        var (weak, strong) = (With(500), With(1500));
        output.WriteLine($"{characterClass}: {weak}; {strong}");
        Assert.True(strong.Fire * 20 > 58 && strong.Fire > strong.Cold);
        Assert.True(strong.Fire > weak.Fire);
    }

    // (Lightning counted 0.65 and fire 2.17 in Act 5 of Hell, where two Black Souls took 1,387 life in 1.7 s: run4687, 2 January 2027.)
    [GoldenTheory]
    [InlineData(CharacterClass.Paladin)]
    [InlineData(CharacterClass.Barbarian)]
    public void Every_kind_of_an_act_counts_not_the_worst_pack_of_each_area_alone(CharacterClass characterClass)
    {
        var character = ThreatAssessmentTests.Barbarian65(AreaId.Harrogath) with { Class = characterClass, BaseStats = new StatList([new Stat(StatId.MaxLife, 1387)]) };
        var threat = ThreatAssessmentTests.Threat(Difficulty.Hell);
        var worth = new ResistNeeds(Data, threat, new ThreatAssessmentTests.Acts(Difficulty.Hell)) { Scheduler = new BesideOwnPlay() }.For(character);
        output.WriteLine($"{characterClass}: {worth}");
        // (80 of lightning and 50 of fire below the cap, for a step of faster casts, 60 life and a level or two: the trade of 14:52:44 was +16 by the old worth, 0.63 and 2.24.)
        Assert.True(80 * worth.Lightning + 50 * worth.Fire > 80 * 0.63 + 50 * 2.24 + 2 * 16);
        var keep = threat.AssessArea(character, AreaId.WorldstoneKeepLevel2);
        Assert.True(keep.Kinds.Count > 5 && keep.Kinds.Max(k => k.LifePerSecond) >= keep.Packs.LifePerSecond);
    }

    // (110 of lightning were given up for faster casts at 0.65 a point, and Black Souls took all of Aldren's life four times after it: 14:52:44 to 15:28:54, 2 January 2027.)
    [GoldenTheory]
    [InlineData(CharacterClass.Paladin)]
    [InlineData(CharacterClass.Sorceress)]
    public void Swings_that_seldom_land_do_not_hide_what_the_elements_do(CharacterClass characterClass)
    {
        var character = ThreatAssessmentTests.Barbarian65(AreaId.Harrogath) with { Class = characterClass, BaseStats = new StatList([new Stat(StatId.MaxLife, 1387)]) };
        var worth = new ResistNeeds(Data, ThreatAssessmentTests.Threat(Difficulty.Hell), new ThreatAssessmentTests.Acts(Difficulty.Hell)) { Scheduler = new BesideOwnPlay() }.For(character);
        output.WriteLine($"{characterClass}: {worth}");
        Assert.True(worth.Lightning > ResistWorth.Usual.Lightning * 1.5);
        Assert.True(worth.Cold > ResistWorth.Usual.Cold);
    }

    // (The crafted amulet changed in Nightmare, on a hunt for Hell's gold, for one of 81 life, and sold: run4306 04:12:29, 28 December 2026.)
    [GoldenFact]
    public void Gear_is_weighed_for_the_difficulty_the_character_goes_back_to()
    {
        var gear = GearEvaluator.FromProfiles(Data, D2Dotnet.Automation.Characters.CharacterProfileProvider.Default);
        var character = ThreatAssessmentTests.Sorceress65(AreaId.LutGholein);
        gear.Difficulty = Difficulty.Nightmare;
        Assert.Equal(Difficulty.Nightmare, gear.Needs(character).Difficulty);
        gear.Difficulty = Difficulty.Hell;
        var hell = gear.Needs(character);
        Assert.Equal(Difficulty.Hell, hell.Difficulty);
        gear.Difficulty = Difficulty.Nightmare;
        Assert.Equal(hell, gear.Needs(character));
        Assert.Equal(Difficulty.Hell, gear.MercenaryNeeds().Difficulty);
    }

    private static ResistNeeds Needs(TaskScheduler? scheduler = null) =>
        new(Data, ThreatAssessmentTests.Threat(Difficulty.Nightmare), new ThreatAssessmentTests.Acts(Difficulty.Nightmare)) { Scheduler = scheduler ?? new BesideOwnPlay() };

    // (Run 2707, 17:51:05: five seconds by the stash while a whole act's packs were weighed.)
    [GoldenFact]
    public void The_character_does_not_wait_for_it()
    {
        var beside = new BesideOwnPlay { Held = true };
        var needs = Needs(beside);
        var character = ThreatAssessmentTests.Barbarian65(AreaId.PandemoniumFortress);
        Assert.Equal(ResistWorth.Usual, needs.For(character));
        Assert.Equal(ResistWorth.Usual, needs.For(character));
        Assert.Equal(1, beside.Waiting);
        // (Nothing is changed into meanwhile.)
        Assert.False(needs.IsKnownFor(character));
        Assert.Equal(1, beside.Waiting);
        beside.Run();
        Assert.True(needs.IsKnownFor(character));
        var worth = needs.For(character);
        Assert.Equal(Needs().For(character), worth);
        Assert.NotEqual(ResistWorth.Usual, worth);
        // (The next act: the last one's until its own is known.)
        Assert.Equal(worth, needs.For(character with { Area = AreaId.Harrogath }));
        Assert.False(needs.IsKnownFor(character with { Area = AreaId.Harrogath }));
    }

    [GoldenFact]
    public void The_better_shield_is_the_one_against_what_is_ahead()
    {
        var gear = GearEvaluator.FromProfiles(Data, D2Dotnet.Automation.Characters.CharacterProfileProvider.Default);
        var character = ThreatAssessmentTests.Sorceress65(AreaId.Harrogath) with { BaseStats = new StatList([new Stat(StatId.Level, 65), new Stat(StatId.Strength, 120), new Stat(StatId.Dexterity, 60)]) };
        Item Shield(uint id, StatId resist, int by) => new()
        {
            Id = new UnitId(id), Class = Data.FindItem("tow")!.Id, Info = Data.FindItem("tow"), Quality = ItemQuality.Magic, IsIdentified = true, Location = ItemLocation.Inventory,
            Stats = new StatList([new Stat(resist, by)]),
        };
        var (fire, cold) = (Shield(1, StatId.FireResist, 30), Shield(2, StatId.ColdResist, 33));
        Assert.True(gear.Gain(cold, character, []) > gear.Gain(fire, character, []));
        gear.ResistWorthOf = _ => new ResistWorth(2, 0.6, 1, 0.6);
        Assert.True(gear.Gain(fire, character, []) > gear.Gain(cold, character, []));
    }
}
