using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Goals;
using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using Xunit;
using Xunit.Abstractions;
using static D2Dotnet.Automation.Tests.Combat.ThreatAssessmentTests;

namespace D2Dotnet.Automation.Tests.Combat;

/// <summary>
/// An act boss's own fight (<see cref="ThreatAssessment.AssessBoss"/>), Nightmare's Diablo above all: his moves by how often the
/// game has him choose each, at her resistances, his Bone Prison as time held, and her time to kill him, for every class.
/// </summary>
public class BossFightTests(ITestOutputHelper output)
{
    [GoldenFact]
    public void Diablos_moves_are_read_from_the_tables_with_his_hose_a_stream_and_his_prison_a_wall()
    {
        var might = new MonsterStrength(GoldenGame.Install!.Data).Of(MonsterId.Diablo, Difficulty.Nightmare, 0, MonsterType.Normal)!;
        foreach (var move in might.Moves)
            output.WriteLine($"{move.Of}: {move.Hits} x {move.Blow}, {move.Frames} frames, {move.Summons}");
        Assert.Equal("Diablo", might.Ai);
        Assert.InRange(might.Life, 90_000, 91_500); // (The Arreat Summit: 90,749.)
        var hose = might.Moves.Single(m => m.Of == "DiabLight");
        Assert.Equal(40, hose.Hits);
        Assert.True(hose.Blow!.Physical > 0 && hose.Blow.Elemental.Any(e => e.Element == Element.Lightning)); // (half physical, half lightning)
        Assert.NotNull(might.Moves.Single(m => m.Of == "DiabPrison").Summons);
        Assert.Contains(might.Moves.Single(m => m.Of == "DiabFire").Blow!.Elemental, e => e.Element == Element.Fire);
        Assert.Contains(might.Moves.Single(m => m.Of == "DiabWall").Blow!.Elemental, e => e.Element == Element.Fire);
    }

    [GoldenFact]
    public void She_as_she_is_kills_nightmare_diablo_with_static_field_first_and_lives()
    {
        var report = Boss(Her());
        Assert.NotEqual(ThreatGrade.Deadly, report.Grade);
        Assert.Contains("Static Field", report.Reason, StringComparison.Ordinal);
        Assert.Contains("hose", report.Reason, StringComparison.Ordinal);
        Assert.InRange(report.Seconds, 15, 120);
        var parts = Assert.IsType<ThreatParts>(report.Parts);
        Assert.Equal(report.LifePerSecond, parts.PerSecond.Values.Sum(), 6);
        // (Without Static Field she needs longer.)
        var without = Boss(Her() with { Skills = Her().Skills.Where(s => s.Key != SkillId.StaticField).ToDictionary() });
        Assert.True(without.Seconds > report.Seconds, $"{without.Seconds} without, {report.Seconds} with");
    }

    [GoldenFact]
    public void A_cold_sorceress_and_a_hammer_paladin_are_judged_by_their_own_skills_and_resistances()
    {
        var cold = Boss(Her() with { Skills = Skills((SkillId.FrozenOrb, 20), (SkillId.ColdMastery, 10), (SkillId.IceBolt, 10), (SkillId.StaticField, 6), (SkillId.Teleport, 1)) });
        var paladin = Boss(Paladin());
        Assert.NotEqual(ThreatGrade.Deadly, cold.Grade);
        // (He kills him, by his hammers against Diablo's magic resistance of 0, if slowly: what it costs him is his gear's matter.)
        Assert.DoesNotContain("cannot kill", paladin.Reason, StringComparison.Ordinal);
        Assert.DoesNotContain("Static Field", paladin.Reason, StringComparison.Ordinal);
        // (At his side the paladin meets his claws and cold touch, which the sorceress from afar does not.)
        Assert.Contains("claws", paladin.Reason, StringComparison.Ordinal);
        Assert.DoesNotContain("claws", cold.Reason, StringComparison.Ordinal);
    }

    [GoldenFact]
    public void Gear_too_weak_is_deadly_and_shuts_terrors_end()
    {
        var weak = Her(life: 420, fire: 10, cold: -20, lightning: -10, poison: 0);
        var report = Boss(weak);
        Assert.Equal(ThreatGrade.Deadly, report.Grade);
        var danger = new PlaceDanger(Threat(Difficulty.Nightmare, healing: 31));
        Assert.NotNull(danger.TooDangerous(weak, AreaId.ChaosSanctuary, Difficulty.Nightmare));
        // (One who cannot hurt him at all cannot win.)
        var harmless = Boss(Her() with { Skills = Skills((SkillId.Teleport, 1)), Stats = Stats((StatId.Level, 67), (StatId.Life, 792), (StatId.MaxLife, 792), (StatId.MinDamage, 1), (StatId.MaxDamage, 2)) });
        Assert.Equal(ThreatGrade.Deadly, harmless.Grade);
        Assert.Contains("cannot kill", harmless.Reason, StringComparison.Ordinal);
    }

    [GoldenFact]
    public void The_chaos_sanctuary_encounter_is_diablo_by_his_own_fight_or_the_worse_of_a_seal()
    {
        var area = Threat(Difficulty.Nightmare, healing: 31).AssessArea(Her(), AreaId.ChaosSanctuary);
        output.WriteLine($"packs: {area.Packs.Reason}");
        output.WriteLine($"encounter: {area.Encounter.Reason}");
        var diablo = Boss(Her());
        Assert.True(area.Encounter.LifeShare >= diablo.LifeShare);
    }

    private ThreatReport Boss(MainPlayer her)
    {
        var report = Threat(Difficulty.Nightmare, healing: 31).AssessBoss(her, MonsterId.Diablo);
        output.WriteLine($"{her.Class}: {report.Grade}, {report.LifeShare:P0} of her life in {report.Seconds:F0} s, {report.LifePerSecond:F0}/s: {report.Reason}"
            + $" [{string.Join(", ", report.Parts!.PerSecond.Select(p => $"{p.Key} {p.Value:F0}/s"))}]");
        return report;
    }

    // Her as the bot has her on 15 December 2026: level 67, 792 life, fire 75, cold 21, lightning 56, poison 51 on her screen
    // (the game keeps them without Nightmare's 40 off).
    private static MainPlayer Her(int life = 792, int fire = 75, int cold = 21, int lightning = 56, int poison = 51) => new()
    {
        Class = CharacterClass.Sorceress, Area = AreaId.ChaosSanctuary, Position = Here,
        Stats = Stats((StatId.Level, 67), (StatId.Life, life), (StatId.MaxLife, life), (StatId.Mana, 400), (StatId.MaxMana, 400), (StatId.Dexterity, 25), (StatId.Defense, 300),
            (StatId.FireResist, fire + 40), (StatId.ColdResist, cold + 40), (StatId.LightningResist, lightning + 40), (StatId.PoisonResist, poison + 40)),
        Skills = Skills((SkillId.FireBolt, 20), (SkillId.FireBall, 20), (SkillId.Meteor, 20), (SkillId.FireMastery, 6), (SkillId.StaticField, 6), (SkillId.Teleport, 1)),
    };

    private static MainPlayer Paladin() => new()
    {
        Class = CharacterClass.Paladin, Area = AreaId.ChaosSanctuary, Position = Here,
        Stats = Stats((StatId.Level, 67), (StatId.Life, 1100), (StatId.MaxLife, 1100), (StatId.Mana, 300), (StatId.MaxMana, 300), (StatId.Dexterity, 60), (StatId.Defense, 1500),
            (StatId.ChanceToBlock, 45), (StatId.Strength, 100), (StatId.MinDamage, 20), (StatId.MaxDamage, 60),
            (StatId.FireResist, 115), (StatId.ColdResist, 100), (StatId.LightningResist, 115), (StatId.PoisonResist, 90)),
        Skills = Skills((SkillId.BlessedHammer, 20), (SkillId.Concentration, 15), (SkillId.BlessedAim, 10), (SkillId.Vigor, 10)),
    };

    private static Dictionary<SkillId, SkillPoints> Skills(params (SkillId Id, ushort Level)[] skills) => skills.ToDictionary(s => s.Id, s => new SkillPoints(s.Level, 0, 0));
}
