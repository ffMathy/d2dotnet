using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Tests.Combat;
using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Data;
using D2Dotnet.Game;
using Xunit.Abstractions;

namespace D2Dotnet.Automation.Tests.Items;

/// <summary>What defence is worth, by the blows it makes miss: to two classes and to the mercenaries.</summary>
public sealed class DefenseNeedsTests(ITestOutputHelper output)
{
    private static GameDatabase Data => GoldenGame.Install!.Data;

    [Fact]
    public void The_chance_to_be_hit_is_the_games()
    {
        // Maxroll's formula: 200% x rating / (rating + defence) x level / (level + level), 5 to 95%.
        Assert.Equal(0.5, HitChance.Of(1000, 50, 1000, 50), 6);
        Assert.Equal(0.95, HitChance.Of(1000, 80, 0, 40), 6);
        Assert.Equal(0.05, HitChance.Of(10, 10, 10_000, 90), 6);
    }

    [Fact]
    public void Between_two_steps_it_goes_straight_and_past_the_last_it_stays()
    {
        var worth = new DefenseWorth(100, [0, 50, 80]);
        Assert.Equal([0, 0, 25, 50, 65, 80, 80], new[] { -20, 0, 50, 100, 150, 200, 900 }.Select(worth.Of));
        Assert.Equal(0.5, worth.Steepest);
        Assert.Equal(0, DefenseWorth.None.Of(1000));
    }

    // (Thornwyn's Guard, hired in Nightmare's Lut Gholein: what the running game held, 28 December 2026.)
    [GoldenFact]
    public void A_mercenary_is_told_from_the_save()
    {
        var hired = new Hirelings(Data);
        var guard = hired.Of(new SavedMercenary(11, 47_495_656, IsDead: true))!;
        Assert.Equal((MonsterId.Guard, 73, 169, 136), (guard.Kind, guard.Level, guard.Strength, guard.Dexterity));
        Assert.NotEmpty(guard.Skills);
        Assert.Equal(MonsterId.Rogue2, hired.Of(new SavedMercenary(0, 0, IsDead: false))!.Kind);
        Assert.Null(hired.Of(new SavedMercenary(9_999, 0, IsDead: false)));
    }

    [GoldenFact]
    public void Two_classes_have_their_own_worth_of_it_whatever_they_wear()
    {
        foreach (var character in new[] { ThreatAssessmentTests.Sorceress65(AreaId.Harrogath), ThreatAssessmentTests.Barbarian65(AreaId.Harrogath) })
        {
            var gear = GearEvaluator.FromProfiles(Data, CharacterProfileProvider.Default);
            gear.Difficulty = Difficulty.Nightmare;
            var life = character.BaseStats.GetValue(StatId.MaxLife) is { } most and > 0 ? most : 600;
            var worth = gear.Needs(character).Defense;
            output.WriteLine($"{character.Class}: {string.Join(", ", new[] { 100, 300, 1000, 3000 }.Select(d => $"{d}: {worth.Of(d):F0}"))} of {life}");
            Assert.True(0 < worth.Of(300) && worth.Of(300) < worth.Of(1000) && worth.Of(1000) < life);
            // (Each point of it saves less than the one before, past the first where their level alone would have them miss.)
            Assert.True(worth.Of(3000) - worth.Of(2000) < worth.Of(1500) - worth.Of(500));
            // (Other gear on, the same answer.)
            Assert.Same(worth, gear.Needs(character with { Stats = new StatList([.. character.Stats.Where(s => s.Id != StatId.Defense), new Stat(StatId.Defense, 4000)]) }).Defense);
            // Other monsters, another worth.
            Assert.NotEqual(worth.Of(300), gear.Needs(character with { Area = AreaId.PandemoniumFortress }).Defense.Of(300));
        }

        // One who stands among them meets more swings than one who casts from afar.
        var needs = new DefenseNeeds(Data, CharacterProfileProvider.Default);
        Assert.True(needs.For(new Struck(65, 600, 20, false), null, Difficulty.Nightmare).Of(500) > needs.For(new Struck(65, 600, 20, true), null, Difficulty.Nightmare).Of(500));
    }

    [GoldenFact]
    public void Two_mercenaries_have_their_own()
    {
        var hired = new Hirelings(Data);
        var (guard, rogue) = (hired.Find(MonsterId.Guard, 75, Difficulty.Hell)!, hired.Find(MonsterId.Rogue2, 75, Difficulty.Hell)!);
        // hireling.txt: a Desert Mercenary of Hell at 75 has 1430 life, 1027 defence and 139 Dexterity.
        Assert.Equal((1430, 1027 + 139 / 4.0, false), (guard.Life, guard.Defense, guard.Shoots));
        Assert.True(rogue.Shoots && rogue.Life < guard.Life);
        Assert.True(hired.Find(MonsterId.IronWolf, 75, Difficulty.Hell)!.Shoots);
        Assert.False(hired.Find(MonsterId.Act5Hireling1Hand, 75, Difficulty.Hell)!.Shoots);
        Assert.Null(hired.Find((MonsterId)0, 75, Difficulty.Hell));

        var gear = GearEvaluator.FromProfiles(Data, CharacterProfileProvider.Default);
        gear.Difficulty = Difficulty.Hell;
        var them = gear.MercenaryNeeds(Them(MonsterId.Guard)).Defense;
        var character = gear.MercenaryNeeds(Them(MonsterId.Rogue2)).Defense;
        output.WriteLine($"guard {them.Of(500):F0}, rogue {character.Of(500):F0} for 500");
        Assert.True(them.Of(500) > character.Of(500) && character.Of(500) > 0);
    }

    // (No Treachery was planned for a guard who died every few minutes in the Maggot Lair of Hell, the runes for it at hand; 29 December 2026.)
    [GoldenFact]
    public void What_gear_casts_on_the_mercenary_when_struck_counts()
    {
        var fade = Data.SkillGifts.Of(SkillId.Fade, 15, _ => 0);
        foreach (var resistance in new[] { StatId.FireResist, StatId.ColdResist, StatId.LightningResist, StatId.PoisonResist })
            Assert.InRange(fade.Single(s => s.Id == resistance).Value, 55, 65);
        Assert.Contains(fade, s => s.Id == StatId.DamageReduced && s.Value > 0);
        // A curse for whoever strikes gives the one struck nothing.
        Assert.Empty(Data.SkillGifts.Of(SkillId.Terror, 10, _ => 0));

        var gear = GearEvaluator.FromProfiles(Data, CharacterProfileProvider.Default);
        gear.Difficulty = Difficulty.Hell;
        var needs = gear.MercenaryNeeds(Them(MonsterId.Guard));
        double Worth(string runeword) => gear.MercenaryScore(Data.RunewordCatalog.Simulate(Data.Runewords.First(r => r.Name == runeword), RunewordPlanner.Planned(Data.FindItem("chn")!, 3), GemSlot.Helm))!.Value;
        output.WriteLine($"Treachery {Worth("Treachery"):F0}, Smoke {Worth("Smoke"):F0}, Stealth {Worth("Stealth"):F0}");
        Assert.True(gear.MercenaryExtra(Data.RunewordCatalog.Simulate(Data.Runewords.First(r => r.Name == "Treachery"), RunewordPlanner.Planned(Data.FindItem("chn")!, 3), GemSlot.Helm), needs) > 50);
        Assert.True(Worth("Treachery") > Worth("Smoke"));
    }

    [GoldenFact]
    public void Their_outfit_takes_the_defence_that_saves_more_than_the_life_beside_it()
    {
        // Two plates alike but for what one's defence and the other's life save: the weighing follows the needs, for a caster and a fighter.
        foreach (var characterClass in new[] { CharacterClass.Sorceress, CharacterClass.Barbarian })
        {
            Item Plate(uint id, int defense, int life) => new()
            {
                Id = new UnitId(id), Class = Data.FindItem("plt")!.Id, Info = Data.FindItem("plt"), Quality = ItemQuality.Magic, IsIdentified = true, Location = ItemLocation.Inventory,
                Stats = new StatList([new Stat(StatId.Defense, defense), new Stat(StatId.MaxLife, life)]),
            };
            var needs = new GearNeeds { Class = characterClass, Caster = characterClass == CharacterClass.Sorceress, Defense = new DefenseWorth(100, [0, 20, 30, 35]) };
            Assert.True(GearValue.Alone(Plate(1, 200, 0), needs) > GearValue.Alone(Plate(2, 100, 5), needs));
            Assert.True(GearValue.Alone(Plate(1, 300, 0), needs) < GearValue.Alone(Plate(2, 200, 10), needs));
        }
    }

    private static Monster Them(MonsterId kind) => new() { Id = new UnitId(9), Class = kind, Stats = new StatList([new Stat(StatId.Level, 75), new Stat(StatId.Life, 100)]) };
}
