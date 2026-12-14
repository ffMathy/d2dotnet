using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Automation.Tests.Navigation;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;
using Xunit;
using Xunit.Abstractions;

namespace D2Dotnet.Automation.Tests.Combat;

/// <summary>
/// The threat of monsters by the game's tables and her stats: the same pack is a danger to one character and nothing to
/// another by the same numbers, and one monster is not fifteen.
/// </summary>
public class ThreatAssessmentTests(ITestOutputHelper output)
{
    private static readonly Point Here = new(100, 100);

    [GoldenFact]
    public void The_tower_packs_do_not_stop_her_at_65_and_could_kill_the_same_sorceress_at_12()
    {
        var strong = Threat(Difficulty.Nightmare).Assess(Sorceress65(AreaId.TowerCellarLevel3), Here, Pack(14, 8, MonsterId.DarkArcher, MonsterId.Devilkin), ThreatStay.Passing);
        var weak = Threat(Difficulty.Nightmare).Assess(Sorceress12(AreaId.TowerCellarLevel3), Here, Pack(14, 8, MonsterId.DarkArcher, MonsterId.Devilkin), ThreatStay.Passing);
        Say(strong);
        Say(weak);
        Assert.False(strong.IsDanger, strong.Reason);
        Assert.Equal(ThreatGrade.Deadly, weak.Grade);
    }

    [GoldenFact]
    public void In_normal_the_countess_tower_is_a_danger_at_12_and_nothing_at_65()
    {
        var pack = Pack(8, 8, MonsterId.DarkArcher, MonsterId.Ghost);
        var weak = Threat(Difficulty.Normal).Assess(Sorceress12(AreaId.TowerCellarLevel3), Here, pack, ThreatStay.Working);
        var strong = Threat(Difficulty.Normal).Assess(Sorceress65(AreaId.TowerCellarLevel3), Here, pack, ThreatStay.Working);
        Say(weak);
        Say(strong);
        Assert.True(weak.IsDanger, weak.Reason);
        Assert.Equal(ThreatGrade.Harmless, strong.Grade);
    }

    [GoldenFact]
    public void One_monster_is_passed_where_fifteen_are_a_danger()
    {
        var threat = Threat(Difficulty.Nightmare);
        var her = Sorceress65(AreaId.TalRashasTomb1);
        var one = threat.Assess(her, Here, Pack(1, 6, MonsterId.BurningDead), ThreatStay.Working);
        var fifteen = threat.Assess(her, Here, Pack(15, 6, MonsterId.BurningDead, MonsterId.Ghoul), ThreatStay.Resting);
        Say(one);
        Say(fifteen);
        Assert.Equal(ThreatGrade.Harmless, one.Grade);
        Assert.True(fifteen.IsDanger, fifteen.Reason);
    }

    [GoldenFact]
    public void A_barbarian_behind_his_armour_stands_what_a_sorceress_flees()
    {
        var threat = Threat(Difficulty.Nightmare);
        var pack = Pack(10, 4, MonsterId.BurningDead, MonsterId.Ghoul);
        var sorceress = threat.Assess(Sorceress65(AreaId.TalRashasTomb1), Here, pack, ThreatStay.Resting);
        var barbarian = threat.Assess(Barbarian65(AreaId.TalRashasTomb1), Here, pack, ThreatStay.Resting);
        Say(sorceress);
        Say(barbarian);
        Assert.True(barbarian.LifeShare < sorceress.LifeShare / 2, $"{barbarian.Reason} / {sorceress.Reason}");
    }

    [GoldenFact]
    public void Less_life_makes_the_same_pack_worse()
    {
        var threat = Threat(Difficulty.Nightmare);
        var her = Sorceress65(AreaId.TalRashasTomb1);
        var pack = Pack(8, 5, MonsterId.BurningDead);
        var hurt = her with { Stats = StatsOf(her, (StatId.Life, 150)) };
        Assert.True(threat.Assess(hurt, Here, pack, ThreatStay.Working).Grade > threat.Assess(her, Here, pack, ThreatStay.Working).Grade);
    }

    [GoldenFact]
    public void A_champion_hits_harder_than_one_of_its_kind_and_its_aura_harder_still()
    {
        var threat = Threat(Difficulty.Hell);
        var her = Sorceress65(AreaId.TalRashasTomb1);
        double Takes(MonsterType type, params int[] mods) =>
            threat.Assess(her, Here, [One(1, MonsterId.BurningDead, new(103, 100)) with { Type = type, Mods = mods }], ThreatStay.Working).LifePerSecond;
        Assert.True(Takes(MonsterType.Champion) > 1.3 * Takes(MonsterType.Normal));
        Assert.True(Takes(MonsterType.Unique, (int)MonsterMod.AuraEnchanted) > 1.3 * Takes(MonsterType.Unique));
    }

    [GoldenFact]
    public void Fighting_a_lightning_enchanted_one_is_deadly_to_a_low_level_and_not_to_a_high_one()
    {
        // (Rakanishu, in the Stony Field: full life to nothing within seconds, the bolts of her own hits.)
        Monster[] rakanishu = [One(1, MonsterId.Carver2, new(112, 100)) with { Type = MonsterType.SuperUnique, Mods = [17, 6] }];
        var threat = Threat(Difficulty.Normal);
        var low = threat.Assess(Sorceress12(AreaId.StonyField) with { Stats = Stats((StatId.Level, 5), (StatId.Life, 60), (StatId.MaxLife, 60)), Skills = Skills((SkillId.FireBolt, 3)) }, Here, rakanishu, ThreatStay.Fighting);
        var high = threat.Assess(Sorceress65(AreaId.StonyField), Here, rakanishu, ThreatStay.Fighting);
        Say(low);
        Say(high);
        Assert.Equal(ThreatGrade.Deadly, low.Grade);
        Assert.False(high.IsDanger, high.Reason);
    }

    [GoldenFact]
    public void What_a_pack_takes_a_second_is_of_the_size_the_logs_show()
    {
        // (Run 2697, the Nightmare tombs at level 65: "losing 17, 19, 21, 32, 34, 49, 52, 53, 53, 63, 93 life a second" at the
        // potions drunk there; three to eight of them at her.)
        var few = Threat(Difficulty.Nightmare).Assess(Sorceress65(AreaId.TalRashasTomb1), Here, Pack(3, 3, MonsterId.BurningDead, MonsterId.Ghoul), ThreatStay.Working);
        var many = Threat(Difficulty.Nightmare).Assess(Sorceress65(AreaId.TalRashasTomb1), Here, Pack(8, 3, MonsterId.BurningDead, MonsterId.Ghoul), ThreatStay.Working);
        Say(few);
        Say(many);
        Assert.InRange(few.LifePerSecond, 12, 60);
        Assert.InRange(many.LifePerSecond, 35, 130);
    }

    [GoldenFact]
    public void An_area_is_judged_before_she_goes_there()
    {
        // (2026-12-14: three deaths in and before the Nightmare Chaos Sanctuary at level 65, none in the tombs.)
        var threat = Threat(Difficulty.Nightmare);
        ThreatReport Of(MainPlayer her, AreaId area)
        {
            var report = threat.AssessArea(her, area);
            output.WriteLine($"{her.Class} {her.Level} in {area}:");
            Say(report);
            return report;
        }

        AreaId[] areas = [AreaId.TowerCellarLevel3, AreaId.TalRashasTomb1, AreaId.RiverOfFlame, AreaId.ChaosSanctuary];
        var sorceress = areas.Select(a => Of(Sorceress65(a), a)).ToList();
        var barbarian = areas.Select(a => Of(Barbarian65(a), a)).ToList();
        Assert.True(sorceress[3].LifeShare > sorceress[0].LifeShare);
        Assert.True(sorceress[3].IsDanger);
        Assert.True(barbarian[3].LifePerSecond > 0);
        Assert.Equal(ThreatGrade.Deadly, Of(Sorceress12(AreaId.ChaosSanctuary), AreaId.ChaosSanctuary).Grade);
        Assert.Same(ThreatReport.None, threat.AssessArea(Sorceress65(AreaId.LutGholein), AreaId.LutGholein));
    }

    [Fact]
    public void Nothing_near_is_no_threat() =>
        Assert.Same(ThreatReport.None, Threat(Difficulty.Hell, new GameDatabase(new NoFiles())).Assess(Sorceress65(AreaId.BloodMoor), Here, [], ThreatStay.Resting));

    private void Say(ThreatReport report) => output.WriteLine($"{report.Grade}: {report.Reason} ({report.LifePerSecond:F0}/s)");

    internal static ThreatAssessment Threat(Difficulty difficulty, GameDatabase? data = null)
    {
        data ??= GoldenGame.Install!.Data;
        var acts = new Acts(difficulty);
        return new ThreatAssessment(data, new MonsterStrength(data), acts, new MonsterQueries(new NavWorld(() => null).Reader, data, acts, new Lazy<IHurtCheck>(() => throw new NotSupportedException())), CharacterProfileProvider.Default);
    }

    internal static Monster One(uint id, MonsterId kind, Point at) => new() { Id = new UnitId(id), Class = kind, Position = at };

    internal static Monster[] Pack(int count, int within, params MonsterId[] kinds) =>
        [.. Enumerable.Range(0, count).Select(i => One((uint)i + 1, kinds[i % kinds.Length], new Point(Here.X + (int)Math.Round(within * Math.Cos(i)), Here.Y + (int)Math.Round(within * Math.Sin(i)))))];

    // (Hearth as run 2697 logs her: "Level 65: strength 85, dexterity 25, vitality 265, energy 35; life 766, mana 267;
    // resistances fire 120, cold 56, lightning 86, poison 86".)
    internal static MainPlayer Sorceress65(AreaId area) => new()
    {
        Class = CharacterClass.Sorceress, Area = area, Position = Here,
        Stats = Stats((StatId.Level, 65), (StatId.Life, 766), (StatId.MaxLife, 766), (StatId.Mana, 267), (StatId.MaxMana, 267), (StatId.Dexterity, 25), (StatId.Defense, 250),
            (StatId.FireResist, 120), (StatId.ColdResist, 56), (StatId.LightningResist, 86), (StatId.PoisonResist, 86)),
        Skills = Skills((SkillId.FireBolt, 20), (SkillId.FireBall, 20), (SkillId.Meteor, 20), (SkillId.FireMastery, 5)),
    };

    internal static MainPlayer Sorceress12(AreaId area) => new()
    {
        Class = CharacterClass.Sorceress, Area = area, Position = Here,
        Stats = Stats((StatId.Level, 12), (StatId.Life, 95), (StatId.MaxLife, 95), (StatId.Mana, 80), (StatId.MaxMana, 80), (StatId.Dexterity, 25), (StatId.Defense, 40)),
        Skills = Skills((SkillId.FireBolt, 8)),
    };

    internal static MainPlayer Barbarian65(AreaId area) => new()
    {
        Class = CharacterClass.Barbarian, Area = area, Position = Here,
        Stats = Stats((StatId.Level, 65), (StatId.Life, 1400), (StatId.MaxLife, 1400), (StatId.Dexterity, 90), (StatId.ChanceToBlock, 50), (StatId.Defense, 2200), (StatId.DamageReduced, 10),
            (StatId.MinDamage, 60), (StatId.MaxDamage, 140), (StatId.Strength, 150),
            (StatId.FireResist, 100), (StatId.ColdResist, 90), (StatId.LightningResist, 90), (StatId.PoisonResist, 80)),
        Skills = Skills((SkillId.Bash, 10), (SkillId.WarCry, 12)),
    };

    internal static StatList Stats(params (StatId Id, int Value)[] stats) => new([.. stats.Select(s => new Stat(s.Id, s.Value))]);

    private static StatList StatsOf(MainPlayer her, params (StatId Id, int Value)[] changed) =>
        new([.. her.Stats.Select(s => changed.FirstOrDefault(c => c.Id == s.Id) is { Value: > 0 } c ? new Stat(s.Id, c.Value) : s)]);

    private static Dictionary<SkillId, SkillPoints> Skills(params (SkillId Id, ushort Level)[] skills) =>
        skills.ToDictionary(s => s.Id, s => new SkillPoints(s.Level, 0, 0));

    private sealed class NoFiles : D2Dotnet.Files.IGameFileProvider
    {
        public bool Exists(string path) => false;

        public byte[]? ReadFile(string path) => null;

        public IEnumerable<string> EnumerateFiles(string directory) => [];
    }

    private sealed class Acts(Difficulty difficulty) : IActMap
    {
        public GeneratedAct Act => new() { Difficulty = difficulty, Levels = [new MapLevel { Id = AreaId.BloodMoor }] };

        public GeneratedAct? KnownAct => Act;
    }
}
