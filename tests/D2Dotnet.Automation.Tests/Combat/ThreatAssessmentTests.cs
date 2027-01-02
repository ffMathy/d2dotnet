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
/// The threat of monsters by the game's tables and their stats: the same pack is a danger to one character and nothing to
/// another by the same numbers, and one monster is not fifteen.
/// </summary>
public class ThreatAssessmentTests(ITestOutputHelper output)
{
    internal static readonly Point Here = new(100, 100);

    [GoldenFact]
    public void The_tower_packs_do_not_stop_them_at_65_and_could_kill_the_same_sorceress_at_12()
    {
        var strong = Threat(Difficulty.Nightmare).Assess(Sorceress65(AreaId.TowerCellarLevel3), Here, Pack(14, 8, MonsterId.DarkArcher, MonsterId.Devilkin), ThreatStay.Passing);
        var weak = Threat(Difficulty.Nightmare).Assess(Sorceress12(AreaId.TowerCellarLevel3), Here, Pack(14, 8, MonsterId.DarkArcher, MonsterId.Devilkin), ThreatStay.Passing);
        Say(strong);
        Say(weak);
        Assert.False(strong.IsDanger, strong.Reason);
        Assert.Equal(ThreatGrade.Deadly, weak.Grade);
    }

    // (Eleven Bone Mages in the Jail, weighed at a quarter for the easy packs there: run4238 09:12:47, 27 December 2026.)
    [GoldenFact]
    public void What_a_place_s_easy_packs_took_makes_no_other_kind_there_less_of_a_threat()
    {
        foreach (var character in new[] { Sorceress65(AreaId.JailLevel3), Barbarian65(AreaId.JailLevel3) })
        {
            var mages = Pack(10, 8, MonsterId.BoneMage4);
            var (tables, easy) = (Threat(Difficulty.Hell), Threat(Difficulty.Hell, place: 0.25, kind: k => k == MonsterId.DarkArcher ? 0.25 : null));
            var said = tables.Assess(character, Here, mages, ThreatStay.Fighting);
            Assert.Equal(said.LifeShare, easy.Assess(character, Here, mages, ThreatStay.Fighting).LifeShare, 6);
            Assert.Equal([MonsterId.BoneMage4], said.ByKind.Keys);
            // The kind that was easy is weighed so; a place that was hard is one for a kind not yet known too; and one known to be hard is.
            Assert.Equal(0.25, easy.Assess(character, Here, Pack(10, 8, MonsterId.DarkArcher), ThreatStay.Fighting).Measured, 6);
            Assert.Equal(2, Threat(Difficulty.Hell, place: 2).Assess(character, Here, mages, ThreatStay.Fighting).Measured, 6);
            Assert.Equal(3, Threat(Difficulty.Hell, place: 0.25, kind: _ => 3).Assess(character, Here, mages, ThreatStay.Fighting).Measured, 6);
            Assert.InRange(easy.Assess(character, Here, Pack(10, 8, MonsterId.BoneMage4, MonsterId.DarkArcher), ThreatStay.Fighting).Measured, 0.26, 0.99);
        }
    }

    // (Ysmira at the Den of Evil in Hell, run4188, 26 December 2026.)
    [GoldenFact]
    public void Hells_den_is_beyond_a_blizzard_alone_and_not_beyond_fire_or_blows()
    {
        var cold = Sorceress65(AreaId.DenOfEvil) with { Skills = Skills((SkillId.Blizzard, 20), (SkillId.GlacialSpike, 20), (SkillId.IceBlast, 1), (SkillId.ColdMastery, 5)) };
        var kinds = Threat(Difficulty.Hell).CannotKillIn(cold, AreaId.DenOfEvil);
        output.WriteLine(string.Join(", ", kinds));
        Assert.Equal(2, kinds.Count);
        Assert.Empty(Threat(Difficulty.Nightmare).CannotKillIn(cold, AreaId.DenOfEvil));
        // (With a two-handed sword of the quality Hell asks for; with one of 60 to 140 the beasts, half immune to blows, are beyond them too.)
        var blows = Barbarian65(AreaId.DenOfEvil);
        Assert.Empty(Threat(Difficulty.Hell).CannotKillIn(blows with { Stats = Stats([.. blows.Stats.Where(s => s.Id is not (StatId.MinDamage or StatId.MaxDamage)).Select(s => (s.Id, s.Value)), (StatId.MinDamage, 150), (StatId.MaxDamage, 350), (StatId.AttackRating, 3000)]) }, AreaId.DenOfEvil));
        // (The Cold Plains draw three kinds of its four: another game may bring others.)
        Assert.Empty(Threat(Difficulty.Hell).CannotKillIn(cold, AreaId.ColdPlains));
        // Fire hurts those two, and not the Fallen, who are nothing to the ice.
        var fire = Threat(Difficulty.Hell).CannotKillIn(Sorceress65(AreaId.DenOfEvil), AreaId.DenOfEvil);
        Assert.Empty(fire.Intersect(kinds));
        // (One the fight passes by is not killed either, whatever a skill of a few points would do to it.)
        Assert.Contains(kinds[0], Threat(Difficulty.Hell, passedBy: kinds[0]).CannotKillIn(Sorceress65(AreaId.DenOfEvil), AreaId.DenOfEvil));
        MainPlayer WithMeteor(int points) => cold with { Skills = Skills((SkillId.Blizzard, 20), (SkillId.GlacialSpike, 20), (SkillId.FireBolt, 1), (SkillId.FireBall, 1), (SkillId.Meteor, (ushort)points), (SkillId.FireMastery, 1)) };
        for (var points = 1; points <= 20; points++)
            output.WriteLine($"Meteor {points}: {string.Join(", ", Threat(Difficulty.Hell).CannotKillIn(WithMeteor(points), AreaId.DenOfEvil))}");
        Assert.Equal(2, Threat(Difficulty.Hell).CannotKillIn(WithMeteor(1), AreaId.DenOfEvil).Count);
    }

    // (The High Council drove Ysmira out of game after game: run4236 08:43:59, 27 December 2026.)
    [GoldenFact]
    public void Hells_Toorc_Icefist_is_beyond_cold_and_fire_and_Nightmares_is_not()
    {
        var both = Sorceress65(AreaId.Travincal) with
        {
            Skills = Skills((SkillId.Blizzard, 20), (SkillId.GlacialSpike, 20), (SkillId.IceBlast, 7), (SkillId.Meteor, 17), (SkillId.FireBall, 1), (SkillId.StaticField, 5), (SkillId.ColdMastery, 3)),
        };
        Assert.True(Threat(Difficulty.Hell).CannotKillBoss(both, AreaId.Travincal, "Toorc Icefist"));
        Assert.False(Threat(Difficulty.Hell).CannotKillBoss(both, AreaId.Travincal, "Geleb Flamefinger"));
        Assert.False(Threat(Difficulty.Nightmare).CannotKillBoss(both, AreaId.Travincal, "Toorc Icefist"));
    }

    [GoldenFact]
    public void Hells_countess_is_beyond_a_blizzard_alone_and_no_other_boss_is_for_that()
    {
        var cold = Sorceress65(AreaId.TowerCellarLevel5) with { Skills = Skills((SkillId.Blizzard, 20), (SkillId.GlacialSpike, 20), (SkillId.IceBlast, 7), (SkillId.ColdMastery, 5)) };
        Assert.True(Threat(Difficulty.Hell).CannotKillBoss(cold, AreaId.TowerCellarLevel5, "TheCountess"));
        Assert.False(Threat(Difficulty.Nightmare).CannotKillBoss(cold, AreaId.TowerCellarLevel5, "The Countess"));
        Assert.False(Threat(Difficulty.Hell).CannotKillBoss(cold, AreaId.Tristram, "Griswold"));
        Assert.False(Threat(Difficulty.Hell).CannotKillBoss(cold, AreaId.ColdPlains, "TheCountess"));
        var blows = Barbarian65(AreaId.TowerCellarLevel5);
        Assert.False(Threat(Difficulty.Hell).CannotKillBoss(blows with { Stats = Stats([.. blows.Stats.Where(s => s.Id is not (StatId.MinDamage or StatId.MaxDamage)).Select(s => (s.Id, s.Value)),
            (StatId.MinDamage, 200), (StatId.MaxDamage, 400)]) }, AreaId.TowerCellarLevel5, "TheCountess"));
    }

    [GoldenFact]
    public void Hells_huntress_is_beyond_cold_alone_and_not_beyond_fire_or_blows()
    {
        var cold = Sorceress65(AreaId.SewersLevel3Act2) with { Skills = Skills((SkillId.Blizzard, 20), (SkillId.GlacialSpike, 20), (SkillId.IceBlast, 7), (SkillId.ColdMastery, 5)) };
        var huntress = One(1, MonsterId.Huntress, Here);
        Assert.True(Threat(Difficulty.Hell).IsBeyond(cold, huntress));
        Assert.False(Threat(Difficulty.Nightmare).IsBeyond(cold, huntress));
        Assert.False(Threat(Difficulty.Hell).IsBeyond(cold, huntress with { Type = MonsterType.Unique }));
        Assert.False(Threat(Difficulty.Hell).IsBeyond(cold, One(2, MonsterId.Radament, Here)));
        Assert.False(Threat(Difficulty.Hell).IsBeyond(Sorceress65(AreaId.SewersLevel3Act2), huntress));
        var blows = Barbarian65(AreaId.SewersLevel3Act2);
        Assert.False(Threat(Difficulty.Hell).IsBeyond(blows with { Stats = Stats([.. blows.Stats.Where(s => s.Id is not (StatId.MinDamage or StatId.MaxDamage)).Select(s => (s.Id, s.Value)),
            (StatId.MinDamage, 200), (StatId.MaxDamage, 400)]) }, huntress));
    }

    [GoldenTheory]
    [InlineData(MonsterId.AbyssKnight, true)] // immune to lightning, and heals nearly as fast as the blasts hurt it
    [InlineData(MonsterId.WorldKiller, false)]
    public void What_heals_as_fast_as_a_trappers_fire_blast_hurts_is_beyond_them(MonsterId kind, bool beyond)
    {
        var trapper = Sorceress65(AreaId.RiverOfFlame) with { Class = CharacterClass.Assassin, Skills = Skills((SkillId.LightningSentry, 20), (SkillId.ShockWeb, 20), (SkillId.ChargedBoltSentry, 20), (SkillId.DeathSentry, 10), (SkillId.FireBlast, 8)) };

        Assert.Equal(beyond, Threat(Difficulty.Hell).IsBeyond(trapper, One(1, kind, Here)));
    }

    // (Fought twice for a hundredth of its life, fifteen minutes' way behind the character: run4489 03:53:28-03:54:12, 30 December 2026.)
    [GoldenTheory]
    [InlineData(17, true)] // lightning enchanted: nothing of the sentries', and Fire Blast at a quarter
    [InlineData(18, false)] // cold enchanted, as often before: nothing to a trapper
    [InlineData(6, false)]
    public void Hephasto_lightning_enchanted_is_beyond_a_trapper_in_that_game_only(int rolled, bool beyond)
    {
        var trapper = Sorceress65(AreaId.RiverOfFlame) with { Class = CharacterClass.Assassin, Skills = Skills((SkillId.LightningSentry, 20), (SkillId.ShockWeb, 20), (SkillId.ChargedBoltSentry, 20), (SkillId.DeathSentry, 10), (SkillId.FireBlast, 8)) };
        var hephasto = One(1, MonsterId.Hephasto, Here) with { Type = MonsterType.SuperUnique, Mods = [27, 30, 7, rolled, 22] };
        Assert.Equal(beyond, Threat(Difficulty.Hell).IsBeyondThisGame(trapper, hephasto));
        Assert.False(Threat(Difficulty.Hell).IsBeyondThisGame(trapper, hephasto with { Type = MonsterType.Unique }));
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
        var character = Sorceress65(AreaId.TalRashasTomb1);
        var one = threat.Assess(character, Here, Pack(1, 6, MonsterId.BurningDead), ThreatStay.Working);
        var fifteen = threat.Assess(character, Here, Pack(15, 6, MonsterId.BurningDead, MonsterId.Ghoul), ThreatStay.Resting);
        Say(one);
        Say(fifteen);
        Assert.Equal(ThreatGrade.Harmless, one.Grade);
        Assert.True(fifteen.IsDanger, fifteen.Reason);
    }

    [GoldenFact]
    public void The_parts_of_the_answer_make_up_the_whole_for_any_class()
    {
        foreach (var character in new[] { Sorceress65(AreaId.DuranceOfHateLevel1), Barbarian65(AreaId.DuranceOfHateLevel1) })
        {
            var report = Threat(Difficulty.Nightmare).Assess(character, Here, Pack(8, 6, MonsterId.UndeadStygianDoll, MonsterId.NightLord), ThreatStay.Fighting);
            var parts = Assert.IsType<ThreatParts>(report.Parts);
            Say(report);
            output.WriteLine(parts + " " + string.Join(", ", parts.PerSecond));
            Assert.Equal(report.LifePerSecond, parts.PerSecond.Values.Sum(), 6);
            Assert.InRange(parts.AtOnce, 1, 8);
            Assert.True(report.MetAtOnce > report.LifeShare, $"{report.MetAtOnce} at once, {report.LifeShare} one after the other");
            Assert.True(parts.HitsPerSecond > 0 && parts.Blasts > 0);
        }
    }

    [GoldenFact]
    public void A_barbarian_behind_their_armour_stands_what_a_sorceress_flees()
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
    public void One_that_blows_up_as_it_dies_is_a_danger_to_stand_by_for_any_class()
    {
        // (The Durance of Hate, 14 December 2026: 97% to 39% and 81% to 10% of a Sorceress's 812 life.)
        var threat = Threat(Difficulty.Nightmare);
        foreach (var character in new[] { Sorceress65(AreaId.DuranceOfHateLevel2), Barbarian65(AreaId.DuranceOfHateLevel2) })
        {
            var (undead, living) = (threat.Assess(character, Here, Pack(1, 3, MonsterId.UndeadStygianDoll), ThreatStay.Working), threat.Assess(character, Here, Pack(1, 3, MonsterId.StygianDoll), ThreatStay.Working));
            Say(undead);
            Assert.False(living.IsDanger, living.Reason);
            if (character.Class == CharacterClass.Sorceress)
                Assert.True(undead.IsDanger, undead.Reason);
        }
    }

    // (Read every 20 ms, Durance of Hate, 14 December 2026: a doll ran up to them at 18 to 19.5 subtiles a second, and each that
    // died at 5 or nearer took 137 to 196 life, two together 370.)
    [GoldenFact]
    public void A_doll_comes_and_blows_up_as_it_was_seen_to()
    {
        var might = new MonsterStrength(Golden.GoldenGame.Install!.Data).Of(MonsterId.UndeadStygianDoll, Difficulty.Nightmare, 55, MonsterType.Normal)!;
        Monster Doll(uint mode, int percent) => new() { Class = MonsterId.UndeadStygianDoll, Mode = mode, Stats = new StatList([new Stat(StatId.VelocityPercent, percent)]) };
        Assert.InRange(might.PaceOf(Doll(2, 125)), 18, 20);
        Assert.InRange(might.PaceOf(Doll(1, 75)), 18, 20); // (standing yet: it will hurry)
        Assert.InRange(might.PaceOf(Doll(2, 60)), 8, 10);  // (chilled)
        Assert.InRange(might.Life * MonsterStrength.BlastOfLife, 137, 196);
        var character = Sorceress65(AreaId.DuranceOfHateLevel2);
        var threat = Threat(Difficulty.Nightmare);
        var (two, four) = (threat.Assess(character, Here, Pack(2, 3, MonsterId.UndeadStygianDoll), ThreatStay.Passing), threat.Assess(character, Here, Pack(4, 3, MonsterId.UndeadStygianDoll), ThreatStay.Passing));
        Say(four);
        Assert.InRange(two.LifeShare, 0.35, 0.65);
        Assert.Equal(ThreatGrade.Deadly, four.Grade);
    }

    // (Worldstone Keep Level 2, Hell, 2 January 2027: bolts of 208 to 290 life at 5 below nothing of lightning resistance, where its Chain Lightning alone is 78 on the average.)
    [GoldenFact]
    public void What_a_monster_adds_to_its_casts_and_its_third_swing_is_in_its_blows()
    {
        var strength = new MonsterStrength(Golden.GoldenGame.Install!.Data);
        var soul = strength.Of(MonsterId.BlackSoul2, Difficulty.Hell, 85, MonsterType.Normal)!;
        Assert.InRange(soul.Blows.Where(b => b.IsSpell).Max(b => b.Elemental.Where(e => e.Element == Element.Lightning).Sum(e => e.Damage)), 150, 220);
        var raider = strength.Of(MonsterId.Marauder, Difficulty.Hell, 85, MonsterType.Normal)!;
        Assert.Contains(raider.Blows, b => !b.IsSpell && b.Elemental.Any(e => e.Element == Element.Cold && e.Damage > 100));
    }

    // (Travincal, Nightmare, 14 December 2026, 19:22:28 to 19:22:45: four or five of the council at them, the character 80 %, then 45 % of
    // 771 life, and dead.)
    [GoldenFact]
    public void The_council_the_character_died_to_stays_deadly_to_walk_through_and_a_danger_to_fight()
    {
        var threat = Threat(Difficulty.Nightmare, healing: 31);
        var character = Sorceress65(AreaId.Travincal);
        // (Their minions carry what they do: "CouncilMember2/Minion/5+9+7" in the logs, 26 times.)
        int[] mods = [(int)MonsterMod.ExtraStrong, (int)MonsterMod.FireEnchanted, (int)MonsterMod.Cursed];
        Monster[] council = [One(1, MonsterId.CouncilMember2, new Point(107, 100)) with { Type = MonsterType.SuperUnique, Mods = [.. mods] },
            .. Enumerable.Range(2, 3).Select(i => One((uint)i, MonsterId.CouncilMember, new Point(104 + 3 * i, 102)) with { Type = MonsterType.Minion, Mods = [.. mods] })];
        foreach (var life in new[] { 766, 617, 347 })
        {
            var now = character with { Stats = StatsOf(character, (StatId.Life, life)) };
            var (through, fought) = (threat.Assess(now, Here, council, ThreatStay.Passing), threat.Assess(now, Here, council, ThreatStay.Fighting));
            Say(through);
            Say(fought);
            Assert.Equal(ThreatGrade.Deadly, through.Grade);
            Assert.True(fought.IsDanger, fought.Reason);
        }
    }

    // (Durance of Hate, 14 December 2026: 23:54:40 two dolls, 300 in one blow, said 62; 18:28:49 62 % of 771 life and three or
    // four dolls near, dead a second later.)
    [GoldenFact]
    public void Bursts_are_one_blow_that_no_potion_eases()
    {
        var threat = Threat(Difficulty.Nightmare, healing: 31);
        var character = Sorceress65(AreaId.DuranceOfHateLevel2);
        var (one, two) = (threat.Assess(character, Here, Pack(1, 8, MonsterId.UndeadStygianDoll), ThreatStay.Fighting), threat.Assess(character, Here, Pack(2, 8, MonsterId.UndeadStygianDoll), ThreatStay.Fighting));
        Say(one);
        Say(two);
        Assert.True(two.LifeShare * 766 >= two.Parts!.Blasts, $"{two.LifeShare * 766:F0} said, {two.Parts.Blasts:F0} of it bursts");
        var hurt = character with { Stats = StatsOf(character, (StatId.Life, 480)) };
        var three = threat.Assess(hurt, Here, Pack(3, 8, MonsterId.UndeadStygianDoll), ThreatStay.Fighting);
        Say(three);
        Assert.Equal(ThreatGrade.Deadly, three.Grade);
        // As many that do not blow up are no such thing, and who has the life for it stands them.
        Assert.True(threat.Assess(hurt, Here, Pack(3, 8, MonsterId.StygianDoll), ThreatStay.Fighting).Grade < ThreatGrade.Deadly);
        Assert.True(threat.Assess(Barbarian65(AreaId.DuranceOfHateLevel2), Here, Pack(3, 8, MonsterId.UndeadStygianDoll), ThreatStay.Fighting).Grade < ThreatGrade.Deadly);
    }

    [GoldenFact]
    public void Less_life_makes_the_same_pack_worse()
    {
        var threat = Threat(Difficulty.Nightmare);
        var character = Sorceress65(AreaId.TalRashasTomb1);
        var pack = Pack(8, 5, MonsterId.BurningDead);
        var hurt = character with { Stats = StatsOf(character, (StatId.Life, 150)) };
        Assert.True(threat.Assess(hurt, Here, pack, ThreatStay.Working).Grade > threat.Assess(character, Here, pack, ThreatStay.Working).Grade);
    }

    [GoldenFact]
    public void A_champion_hits_harder_than_one_of_its_kind_and_its_aura_harder_still()
    {
        var threat = Threat(Difficulty.Hell);
        var character = Sorceress65(AreaId.TalRashasTomb1);
        double Takes(MonsterType type, params int[] mods) =>
            threat.Assess(character, Here, [One(1, MonsterId.BurningDead, new(103, 100)) with { Type = type, Mods = mods }], ThreatStay.Working).LifePerSecond;
        Assert.True(Takes(MonsterType.Champion) > 1.3 * Takes(MonsterType.Normal));
        Assert.True(Takes(MonsterType.Unique, (int)MonsterMod.AuraEnchanted) > 1.3 * Takes(MonsterType.Unique));
    }

    // (Three packs in one tunnel of the Maggot Lair, each one's modifiers in everyone's blows: said to take 64,839 life, took 1,316; run4646 02:48:52, 2 January 2027.)
    [GoldenFact]
    public void What_makes_one_hit_harder_is_in_its_own_blows_and_an_aura_in_everyones()
    {
        var threat = Threat(Difficulty.Hell);
        var character = Sorceress65(AreaId.TalRashasTomb1);
        double Takes(int[] ofOne, int[] ofOther) => threat.Assess(character, Here,
        [
            One(1, MonsterId.BurningDead, new(103, 100)) with { Mods = ofOne },
            One(2, MonsterId.BurningDead, new(100, 103)) with { Mods = ofOther },
        ], ThreatStay.Working).LifePerSecond;
        var (plain, strong, both) = (Takes([], []), Takes([(int)MonsterMod.ExtraStrong], []), Takes([(int)MonsterMod.ExtraStrong], [(int)MonsterMod.ExtraStrong]));
        Assert.Equal((plain + both) / 2, strong, 1);
        Assert.True(Takes([(int)MonsterMod.AuraEnchanted], []) > 1.4 * plain);
        Assert.Equal(plain, Takes([(int)MonsterMod.MultipleShots], []), 1);
    }

    [GoldenFact]
    public void Fighting_a_lightning_enchanted_one_is_deadly_to_a_low_level_and_not_to_a_high_one()
    {
        // (Rakanishu, in the Stony Field: full life to nothing within seconds, the bolts of their own hits.)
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
        // potions drunk there; three to eight of them at them.)
        var few = Threat(Difficulty.Nightmare).Assess(Sorceress65(AreaId.TalRashasTomb1), Here, Pack(3, 3, MonsterId.BurningDead, MonsterId.Ghoul), ThreatStay.Working);
        var many = Threat(Difficulty.Nightmare).Assess(Sorceress65(AreaId.TalRashasTomb1), Here, Pack(8, 3, MonsterId.BurningDead, MonsterId.Ghoul), ThreatStay.Working);
        Say(few);
        Say(many);
        Assert.InRange(few.LifePerSecond, 12, 60);
        Assert.InRange(many.LifePerSecond, 35, 130);
    }

    [GoldenFact]
    public void The_chaos_sanctuary_and_the_durance_are_too_dangerous_for_them_and_the_tombs_are_not()
    {
        // (2026-12-14: killed three times in and before the Nightmare Chaos Sanctuary at level 65, twice beside a seal boss and
        // their guards: fire 63 and cold -9 on their screen, 14 and -58 under their Lower Resist.)
        var sorceress = Shown(Sorceress65(AreaId.KurastDocks), fire: 63, cold: -9, lightning: 26, poison: 21);
        var sanctuary = Area(sorceress, AreaId.ChaosSanctuary);
        Assert.Equal(ThreatGrade.Deadly, sanctuary.Encounter.Grade);
        Assert.Contains("cursed", sanctuary.Packs.Reason, StringComparison.Ordinal);
        // (The Durance for its dolls alone, which run at 19.5 a second and blow up for a sixth of their own life: 124 to 204 of
        // theirs each, 21 of the 52 killed near them; two deaths in it and on the way to it within an hour, 2026-12-14.)
        foreach (var durance in new[] { AreaId.DuranceOfHateLevel1, AreaId.DuranceOfHateLevel2 })
        {
            var threat = Area(sorceress, durance);
            Assert.Equal(ThreatGrade.Deadly, threat.Packs.Grade);
            Assert.Contains("Doll", threat.Packs.Reason, StringComparison.Ordinal);
            Assert.Same(ThreatReport.None, threat.Encounter);
        }

        var tomb = Area(sorceress, AreaId.TalRashasTomb1);
        Assert.True(tomb.Worst.Grade < ThreatGrade.Deadly, tomb.Worst.Reason);
    }

    [GoldenFact]
    public void A_barbarian_in_armour_stands_the_chaos_sanctuary_better_and_both_die_there_at_12()
    {
        var barbarian = Area(Shown(Barbarian65(AreaId.KurastDocks), fire: 75, cold: 75, lightning: 75, poison: 75), AreaId.ChaosSanctuary);
        var sorceress = Area(Shown(Sorceress65(AreaId.KurastDocks), fire: 63, cold: -9, lightning: 26, poison: 21), AreaId.ChaosSanctuary);
        Assert.True(barbarian.Encounter.LifeShare < sorceress.Encounter.LifeShare);
        Assert.Equal(ThreatGrade.Deadly, Area(Sorceress12(AreaId.KurastDocks), AreaId.ChaosSanctuary).Packs.Grade);
        Assert.Same(ThreatReport.None, Area(Sorceress65(AreaId.LutGholein), AreaId.LutGholein).Worst);
    }

    // (The game keeps them without Nightmare's 40 off.)
    private static MainPlayer Shown(MainPlayer character, int fire, int cold, int lightning, int poison) => character with
    {
        Stats = new([.. character.Stats.Where(s => s.Id is not (StatId.FireResist or StatId.ColdResist or StatId.LightningResist or StatId.PoisonResist)),
            .. Stats((StatId.FireResist, fire + 40), (StatId.ColdResist, cold + 40), (StatId.LightningResist, lightning + 40), (StatId.PoisonResist, poison + 40))]),
    };

    private AreaThreat Area(MainPlayer character, AreaId area)
    {
        // (31: "the best the character can drink heals 31 a second", run 2699.)
        var threat = Threat(Difficulty.Nightmare, healing: 31).AssessArea(character, area);
        output.WriteLine($"{character.Class} {character.Level} in {area}:");
        Say(threat.Packs);
        Say(threat.Encounter);
        return threat;
    }

    [Fact]
    public void Nothing_near_is_no_threat() =>
        Assert.Same(ThreatReport.None, Threat(Difficulty.Hell, new GameDatabase(new NoFiles())).Assess(Sorceress65(AreaId.BloodMoor), Here, [], ThreatStay.Resting));

    private void Say(ThreatReport report) => output.WriteLine($"{report.Grade}: {report.Reason} ({report.LifePerSecond:F0}/s)");

    internal static ThreatAssessment Threat(Difficulty difficulty, GameDatabase? data = null, double healing = 0, Func<MonsterId, double>? share = null, MonsterId? passedBy = null,
        double? place = null, Func<MonsterId, double?>? kind = null)
    {
        data ??= GoldenGame.Install!.Data;
        var acts = new Acts(difficulty);
        return new ThreatAssessment(data, new MonsterStrength(data), acts, new MonsterQueries(new NavWorld(() => null).Reader, data, acts, new Lazy<IHurtCheck>(() => new PassesBy(passedBy))), CharacterProfileProvider.Default, _ => healing) { StrikeShare = share, Measured = place is null ? null : _ => place, MeasuredKind = kind };
    }

    private sealed class PassesBy(MonsterId? kind) : IHurtCheck
    {
        public bool CanHurt(MainPlayer player, Monster monster) => monster.Class != kind;
    }

    // (Thresh Socket in Hell's Arreat Plateau, 14 steps off: 487 of 1,036 life in one blow, 27 December 2026.)
    [GoldenFact]
    public void A_siege_beasts_stomp_counts_from_as_far_as_it_shakes_the_ground()
    {
        var strength = new MonsterStrength(Golden.GoldenGame.Install!.Data);
        var beast = strength.Of(MonsterId.BloodBringer, Difficulty.Hell, 81, MonsterType.SuperUnique)!;
        Assert.Equal((25, MonsterStrength.SwingReach), (beast.StrikesAround, beast.Reach));
        Assert.Equal(0, strength.Of(MonsterId.Zombie, Difficulty.Hell, 81, MonsterType.Normal)!.StrikesAround);
        var threat = Threat(Difficulty.Hell);
        foreach (var character in new[] { Sorceress65(AreaId.ArreatPlateau), Barbarian65(AreaId.ArreatPlateau) })
        {
            ThreatReport From(int off) => threat.Assess(character, Here, [One(1, MonsterId.BloodBringer, new Point(Here.X + off, Here.Y))], ThreatStay.Hopping);
            Say(From(14));
            Assert.True(From(14).LifeShare > 0);
            Assert.True(From(4).LifeShare > From(14).LifeShare);
            Assert.Equal(0, From(30).LifeShare);
        }
    }

    internal static Monster One(uint id, MonsterId kind, Point at) => new() { Id = new UnitId(id), Class = kind, Position = at };

    internal static Monster[] Pack(int count, int within, params MonsterId[] kinds) =>
        [.. Enumerable.Range(0, count).Select(i => One((uint)i + 1, kinds[i % kinds.Length], new Point(Here.X + (int)Math.Round(within * Math.Cos(i)), Here.Y + (int)Math.Round(within * Math.Sin(i)))))];

    // (Hearth as run 2697 logs them: "Level 65: strength 85, dexterity 25, vitality 265, energy 35; life 766, mana 267;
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

    private static StatList StatsOf(MainPlayer character, params (StatId Id, int Value)[] changed) =>
        new([.. character.Stats.Select(s => changed.FirstOrDefault(c => c.Id == s.Id) is { Value: > 0 } c ? new Stat(s.Id, c.Value) : s)]);

    private static Dictionary<SkillId, SkillPoints> Skills(params (SkillId Id, ushort Level)[] skills) =>
        skills.ToDictionary(s => s.Id, s => new SkillPoints(s.Level, 0, 0));

    private sealed class NoFiles : D2Dotnet.Files.IGameFileProvider
    {
        public bool Exists(string path) => false;

        public byte[]? ReadFile(string path) => null;

        public IEnumerable<string> EnumerateFiles(string directory) => [];
    }

    internal sealed class Acts(Difficulty difficulty) : IActMap
    {
        public GeneratedAct Act => new() { Difficulty = difficulty, Levels = [new MapLevel { Id = AreaId.BloodMoor }] };

        public GeneratedAct? KnownAct => Act;
    }
}
