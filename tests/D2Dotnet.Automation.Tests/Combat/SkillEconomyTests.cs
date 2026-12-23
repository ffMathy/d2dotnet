using System.Collections.Frozen;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Combat;

// "Look at the target's life and what damage each would have against that target, compared with their cost of mana and cast
// rate", "also account the monster's life, defense, resistances" (2026-12-14): over the game's own tables.
public sealed partial class FightEngineTests
{
    [GoldenFact]
    public void A_monsters_life_is_its_kinds_at_its_level_with_what_the_game_gives_champions_and_uniques()
    {
        var powers = new MonsterPowers(GoldenGame.Install!.Data);
        // (monstats.txt 70 to 100 percent of monlvl.txt's 1,480 at level 64 in Nightmare; monumod.txt: champion 150, minion 75, unique 200.)
        Assert.Equal(1480 * 0.85, powers.Of(MonsterId.Skeleton, MonsterType.Normal, Difficulty.Nightmare, 64)!.Life, 1);
        Assert.Equal(1549 * 0.85 * 2.5, powers.Of(MonsterId.Skeleton, MonsterType.Champion, Difficulty.Nightmare, 64)!.Life, 1);
        Assert.Equal(1583 * 0.85 * 3, powers.Of(MonsterId.Skeleton, MonsterType.Unique, Difficulty.Nightmare, 64)!.Life, 1);
        Assert.Equal(1583 * 0.85 * 1.75, powers.Of(MonsterId.Skeleton, MonsterType.Minion, Difficulty.Nightmare, 64)!.Life, 1);
        // A boss has its own level and no bonus on top.
        Assert.Equal(powers.Of(MonsterId.Diablo, MonsterType.Normal, Difficulty.Nightmare, 0)!.Life, powers.Of(MonsterId.Diablo, MonsterType.Unique, Difficulty.Nightmare, 64)!.Life, 1);
    }

    private static (Fixture F, SkillEconomy Economy) Economic(Difficulty difficulty, CharacterClass who, int level, int mana, int most, params (SkillId Skill, int Points)[] skills)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.Roles.Character = f.Roles.Character with
        {
            Class = who,
            Stats = new StatList([new Stat(StatId.Life, 500), new Stat(StatId.MaxLife, 500), new Stat(StatId.Level, level), new Stat(StatId.Mana, mana), new Stat(StatId.MaxMana, most),
                new Stat(StatId.Dexterity, 100), new Stat(StatId.MinDamage, 20), new Stat(StatId.MaxDamage, 60)]),
            Skills = skills.ToDictionary(s => s.Skill, s => new SkillPoints((ushort)s.Points, 0, 0)).ToFrozenDictionary(),
        };
        return (f, new SkillEconomy(new SkillOnTarget(f.Data, f.Monsters, () => difficulty), f.Monsters, f.Mana));
    }

    private static SkillOnTarget OnTarget(Fixture f) => new(f.Data, f.Monsters, () => Difficulty.Nightmare);

    private static Monster Left(Monster monster, int percent) => monster with { Stats = new StatList([new Stat(StatId.Life, Monster.FullLife * percent / 100)]) };

    [GoldenFact]
    public void Of_two_bolts_the_stronger_at_full_life_and_the_cheaper_for_the_last_of_it()
    {
        var (f, economy) = Economic(Difficulty.Nightmare, CharacterClass.Sorceress, 65, 100, 300, (SkillId.FireBolt, 20), (SkillId.FireBall, 20), (SkillId.FireMastery, 10));
        var foe = Foe(1, new Point(112, 100), MonsterId.Skeleton);
        f.World.Monsters.Add(foe);
        SkillId[] both = [SkillId.FireBall, SkillId.FireBolt];
        Assert.Equal(SkillId.FireBall, economy.Best(f.Roles.Character, SkillId.FireBolt, Left(foe, 100), both));
        // A bolt does for it too: the one that costs less.
        Assert.Equal(SkillId.FireBolt, economy.Best(f.Roles.Character, SkillId.FireBall, Left(foe, 1), both));
        // With two others in its blast the ball is worth it all the same.
        f.World.Monsters.AddRange([Foe(2, new Point(113, 101)), Foe(3, new Point(112, 102))]);
        f.World.Monsters[1] = Left(f.World.Monsters[1], 100);
        f.World.Monsters[2] = Left(f.World.Monsters[2], 100);
        Assert.Equal(SkillId.FireBall, economy.Best(f.Roles.Character, SkillId.FireBolt, Left(foe, 1), both));
    }

    [GoldenFact]
    public void Zeals_two_swings_are_taken_over_one_Sacrifice_while_an_aura_adds_to_each_hit()
    {
        var (f, economy) = Economic(Difficulty.Normal, CharacterClass.Paladin, 12, 39, 39, (SkillId.Sacrifice, 3), (SkillId.Zeal, 1), (SkillId.HolyFire, 5));
        // Aldren's scepter and Holy Fire, run3949 20:28:15.
        f.Roles.Character = f.Roles.Character with
        {
            Stats = new StatList([.. f.Roles.Character.Stats.Where(s => s.Id is not (StatId.MinDamage or StatId.MaxDamage)),
                new Stat(StatId.MinDamage, 7), new Stat(StatId.MaxDamage, 13), new Stat(StatId.FireMinDamage, 18), new Stat(StatId.FireMaxDamage, 42)]),
        };
        var foe = Left(Foe(1, new Point(103, 100), MonsterId.Radament), 100);
        f.World.Monsters.Add(foe);
        SkillId[] both = [SkillId.Zeal, SkillId.Sacrifice];
        Assert.Equal(SkillId.Zeal, economy.Best(f.Roles.Character, SkillId.Zeal, foe, both));
        // One that a single blow does for: the one that costs nothing.
        Assert.Equal(SkillId.Sacrifice, economy.Best(f.Roles.Character, SkillId.Zeal, Left(foe, 1), both));

        var damage = new SkillDamage(f.Data);
        static int Points(SkillId s) => s == SkillId.Sacrifice ? 3 : 0;
        Assert.Equal((2, 5, 5, 1), (damage.Strikes(SkillId.Zeal, 1), damage.Strikes(SkillId.Zeal, 4), damage.Strikes(SkillId.Zeal, 20), damage.Strikes(SkillId.Sacrifice, 3)));
        // (180 and 15 a level past the first; Zeal none before its fifth level but Sacrifice's synergy.)
        Assert.Equal((210, 36), (damage.WeaponPercent(SkillId.Sacrifice, 3, Points), damage.WeaponPercent(SkillId.Zeal, 1, Points)));
        // Another class's: a Druid's Fury.
        Assert.Equal((3, 117), (damage.Strikes(SkillId.Fury, 2), damage.WeaponPercent(SkillId.Fury, 2, _ => 0)));
    }

    [GoldenFact]
    public void What_the_target_resists_counts_and_one_of_another_family_is_not_taken()
    {
        var (f, economy) = Economic(Difficulty.Nightmare, CharacterClass.Sorceress, 65, 300, 300, (SkillId.FireBall, 20), (SkillId.GlacialSpike, 20), (SkillId.Meteor, 20), (SkillId.Blizzard, 20));
        var foe = Left(Foe(1, new Point(112, 100), MonsterId.Skeleton), 100);
        var fireproof = foe with { Stats = new StatList([new Stat(StatId.Life, Monster.FullLife), new Stat(StatId.FireResist, 90)]) };
        SkillId[] all = [SkillId.FireBall, SkillId.GlacialSpike, SkillId.Meteor, SkillId.Blizzard];
        Assert.Equal(SkillId.FireBall, economy.Best(f.Roles.Character, SkillId.FireBall, foe, all));
        Assert.Equal(SkillId.GlacialSpike, economy.Best(f.Roles.Character, SkillId.FireBall, fireproof, all));
        Assert.Equal(SkillId.Blizzard, economy.Best(f.Roles.Character, SkillId.Meteor, fireproof, all));
        Assert.Equal(SkillFamily.AtItsSpot, OnTarget(f).FamilyOf(SkillId.Meteor));
        Assert.Equal(SkillFamily.Spraying, OnTarget(f).FamilyOf(SkillId.FrozenOrb));
        Assert.Null(OnTarget(f).FamilyOf(SkillId.ChargedBolt)); // its many bolts are not in the table's damage
    }

    [GoldenFact]
    public void An_arrow_has_to_hit_its_targets_defence_and_the_weapons_damage_counts()
    {
        var (f, economy) = Economic(Difficulty.Nightmare, CharacterClass.Amazon, 40, 200, 200, (SkillId.FireArrow, 10), (SkillId.ExplodingArrow, 10));
        var foe = Left(Foe(1, new Point(112, 100), MonsterId.Skeleton), 100);
        var power = OnTarget(f).PowerOf(f.Roles.Character, foe)!;
        Assert.InRange(OnTarget(f).ChanceToHit(f.Roles.Character, foe), 0.05, 0.95);
        Assert.True(power.Defense > 0);
        Assert.True(OnTarget(f).DamageTo(f.Roles.Character, SkillId.FireArrow, foe) > 0);
        // One ten levels on hits more often.
        var later = f.Roles.Character with { Stats = new StatList([.. f.Roles.Character.Stats.Where(s => s.Id != StatId.Level), new Stat(StatId.Level, 50)]) };
        Assert.True(OnTarget(f).ChanceToHit(later, foe) > OnTarget(f).ChanceToHit(f.Roles.Character, foe));
        Assert.Equal(SkillFamily.Flying, OnTarget(f).FamilyOf(SkillId.FireArrow));
        Assert.Equal(SkillFamily.Blow, OnTarget(f).FamilyOf(SkillId.Bash));
    }

    [Fact]
    public void Mana_costs_nothing_with_a_full_orb_and_more_the_emptier_it_is()
    {
        MainPlayer With(int mana) => new Fixture().Roles.Character with { Stats = new StatList([new Stat(StatId.Mana, mana), new Stat(StatId.MaxMana, 300)]) };
        Assert.Equal(0, SkillEconomy.SecondsPerMana(With(300)));
        Assert.True(SkillEconomy.SecondsPerMana(With(50)) > 5 * SkillEconomy.SecondsPerMana(With(200)));
    }
}
