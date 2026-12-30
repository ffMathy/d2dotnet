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
/// An act boss's own fight (<see cref="ThreatAssessment.AssessBoss"/>), Nightmare's Diablo above all: their moves by how often the
/// game has them choose each, at their resistances, their Bone Prison as time held, and their time to kill them, for every class.
/// </summary>
public class BossFightTests(ITestOutputHelper output)
{
    [GoldenFact]
    public void Diablos_moves_are_read_from_the_tables_with_their_hose_a_stream_and_their_prison_a_wall()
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
    public void The_character_as_the_character_is_kills_nightmare_diablo_with_static_field_first_and_lives()
    {
        var report = Boss(Character());
        Assert.NotEqual(ThreatGrade.Deadly, report.Grade);
        Assert.Contains("Static Field", report.Reason, StringComparison.Ordinal);
        Assert.Contains("hose", report.Reason, StringComparison.Ordinal);
        Assert.InRange(report.Seconds, 15, 120);
        var parts = Assert.IsType<ThreatParts>(report.Parts);
        Assert.Equal(report.LifePerSecond, parts.PerSecond.Values.Sum(), 6);
        // (Without Static Field the character needs longer.)
        var without = Boss(Character() with { Skills = Character().Skills.Where(s => s.Key != SkillId.StaticField).ToDictionary() });
        Assert.True(without.Seconds > report.Seconds, $"{without.Seconds} without, {report.Seconds} with");
    }

    [GoldenFact]
    public void A_cold_sorceress_and_a_hammer_paladin_are_judged_by_their_own_skills_and_resistances()
    {
        var cold = Boss(Character() with { Skills = Skills((SkillId.FrozenOrb, 20), (SkillId.ColdMastery, 10), (SkillId.IceBolt, 10), (SkillId.StaticField, 6), (SkillId.Teleport, 1)) });
        var paladin = Boss(Paladin());
        Assert.NotEqual(ThreatGrade.Deadly, cold.Grade);
        // (They kill them, by their hammers against Diablo's magic resistance of 0, if slowly: what it costs them is their gear's matter.)
        Assert.DoesNotContain("cannot kill", paladin.Reason, StringComparison.Ordinal);
        Assert.DoesNotContain("Static Field", paladin.Reason, StringComparison.Ordinal);
        // (At their side the paladin meets their claws and cold touch, which the sorceress from afar does not.)
        Assert.Contains("claws", paladin.Reason, StringComparison.Ordinal);
        Assert.DoesNotContain("claws", cold.Reason, StringComparison.Ordinal);
    }

    [GoldenFact]
    public void Gear_too_weak_is_deadly_and_shuts_terrors_end()
    {
        var weak = Character(life: 420, fire: 10, cold: -20, lightning: -10, poison: 0);
        var report = Boss(weak);
        Assert.Equal(ThreatGrade.Deadly, report.Grade);
        var danger = new PlaceDanger(Threat(Difficulty.Nightmare, healing: 31));
        Assert.NotNull(danger.TooDangerous(weak, AreaId.ChaosSanctuary, Difficulty.Nightmare));
        // (One who cannot hurt them at all cannot win.)
        var harmless = Boss(Character() with { Skills = Skills((SkillId.Teleport, 1)), Stats = Stats((StatId.Level, 67), (StatId.Life, 792), (StatId.MaxLife, 792), (StatId.MinDamage, 1), (StatId.MaxDamage, 2)) });
        Assert.Equal(ThreatGrade.Deadly, harmless.Grade);
        Assert.Contains("cannot kill", harmless.Reason, StringComparison.Ordinal);
    }

    [GoldenFact]
    public void The_chaos_sanctuary_encounter_is_diablo_by_their_own_fight_or_the_worse_of_a_seal()
    {
        var area = Threat(Difficulty.Nightmare, healing: 31).AssessArea(Character(), AreaId.ChaosSanctuary);
        output.WriteLine($"packs: {area.Packs.Reason}");
        output.WriteLine($"encounter: {area.Encounter.Reason}");
        var diablo = Boss(Character());
        Assert.True(area.Encounter.LifeShare >= diablo.LifeShare);
    }

    // (The Ancients of run4257, 27 December 2026: 47 s on Korlic and Talic, both Lightning Enchanted, and nothing of either taken by Static Field.)
    [GoldenFact]
    public void Hells_Ancients_that_Static_Field_takes_nothing_from_take_much_longer_to_kill()
    {
        var threat = Threat(Difficulty.Hell);
        var character = Character() with
        {
            Area = AreaId.ArreatSummit,
            Skills = Skills((SkillId.Blizzard, 20), (SkillId.GlacialSpike, 20), (SkillId.Meteor, 20), (SkillId.IceBlast, 7), (SkillId.StaticField, 5), (SkillId.ColdMastery, 3), (SkillId.Teleport, 1)),
        };
        double Times(MonsterId ancient, params int[] mods)
        {
            Monster With(params int[] rolled) => new() { Id = new UnitId(1), Class = ancient, Type = MonsterType.SuperUnique, Position = Here, Mods = [22, .. rolled] };
            var (plain, rolled) = (threat.SecondsToKill(character, With()), threat.SecondsToKill(character, With(mods)));
            output.WriteLine($"{ancient} {string.Join(",", mods)}: {rolled:F1} s against {plain:F1}");
            return rolled / plain;
        }

        foreach (var ancient in new[] { MonsterId.AncientBarbarian, MonsterId.AncientBarbarian2, MonsterId.AncientBarbarian3 })
            foreach (var mod in new[] { 6, 8, 9, 17, 18, 25, 28 })
                Times(ancient, mod);
        Assert.True(Times(MonsterId.AncientBarbarian, (int)MonsterMod.LightningEnchanted) >= 1.5);
        Assert.True(Times(MonsterId.AncientBarbarian3, (int)MonsterMod.LightningEnchanted) >= 1.5);
        Assert.Equal(1, Times(MonsterId.AncientBarbarian, 25), 2);
    }

    // (Reckoned with their bare swings, and refused for a stone skin that Fire Blast does not meet: run4534 18:53-19:01, 30 December 2026.)
    [GoldenTheory]
    [InlineData(8, true)]
    [InlineData(3, false)] // too few points to be an attack
    public void One_immune_to_a_trappers_traps_is_reckoned_with_the_Fire_Blast_kept_for_it(ushort points, bool thrown)
    {
        var threat = Threat(Difficulty.Hell);
        var character = Character() with
        {
            Class = CharacterClass.Assassin,
            Area = AreaId.ArreatSummit,
            Skills = Skills((SkillId.LightningSentry, 20), (SkillId.ChargedBoltSentry, 20), (SkillId.ShockWeb, 20), (SkillId.FireBlast, points)),
        };
        double Seconds(params int[] rolled) =>
            threat.SecondsToKill(character, new Monster { Id = new UnitId(1), Class = MonsterId.AncientBarbarian2, Type = MonsterType.SuperUnique, Position = Here, Mods = [22, .. rolled] });
        var (plain, stone, resistant) = (Seconds(), Seconds((int)MonsterMod.StoneSkin), Seconds((int)MonsterMod.MagicResistant));
        output.WriteLine($"{points} points: {plain:F0} s, stone skin {stone:F0} s, magic resistant {resistant:F0} s");

        Assert.Equal(thrown, plain < 5000);
        Assert.True(stone < plain * 1.1, $"stone skin {stone:F0} s against {plain:F0}");
        Assert.Equal(thrown, resistant > plain * 1.5);
    }

    private ThreatReport Boss(MainPlayer character)
    {
        var report = Threat(Difficulty.Nightmare, healing: 31).AssessBoss(character, MonsterId.Diablo);
        output.WriteLine($"{character.Class}: {report.Grade}, {report.LifeShare:P0} of their life in {report.Seconds:F0} s, {report.LifePerSecond:F0}/s: {report.Reason}"
            + $" [{string.Join(", ", report.Parts!.PerSecond.Select(p => $"{p.Key} {p.Value:F0}/s"))}]");
        return report;
    }

    // Them as the bot has them on 15 December 2026: level 67, 792 life, fire 75, cold 21, lightning 56, poison 51 on their screen
    // (the game keeps them without Nightmare's 40 off).
    private static MainPlayer Character(int life = 792, int fire = 75, int cold = 21, int lightning = 56, int poison = 51) => new()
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
