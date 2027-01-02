using D2Dotnet.Data;
using System.Collections.Frozen;
using D2Dotnet.Automation.Build;
using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Characters;

/// <summary>
/// Stage 44 of the architecture's migration: <see cref="Profiles.Hammerdin"/>, the Paladin's build. Its decisions: the phase the character
/// fights in (Zeal's swings before the respec, the hammers' standing after it), the aura the character holds, the respec at 19 in
/// Normal and the plan after it, the points as the plan spends them level by level (the game's skill table, the reset at
/// 19), the stats, the bind list, the belt, the mercenary and the immunity. The live run is the stage's deferred check.
/// </summary>
public sealed class HammerdinProfileTests
{
    private static CharacterProfile Hammerdin => Profiles.Hammerdin;

    private static MainPlayer Character(int level = 10, AreaId area = AreaId.BloodMoor, SkillId right = SkillId.AttackSkill, params (SkillId Skill, int Points)[] skills) => new()
    {
        Class = CharacterClass.Paladin,
        IsMainPlayer = true,
        Name = "Ayla",
        Area = area,
        RightSkill = right,
        Stats = new StatList([new Stat(StatId.Level, level)]),
        BaseStats = new StatList([new Stat(StatId.Level, level), new Stat(StatId.Energy, 15)]),
        Skills = skills.ToFrozenDictionary(s => s.Skill, s => new SkillPoints((ushort)s.Points, 0, 0)),
    };

    // ---- The profile ----

    [Fact]
    public void The_paladin_plays_the_hammerdin_proven_live()
    {
        Assert.Same(Hammerdin, Profiles.Builtin[CharacterClass.Paladin]);
        Assert.Same(Hammerdin, CharacterProfileProvider.Default.For(CharacterClass.Paladin));
        Assert.Equal(("Hammerdin", CharacterClass.Paladin), (Hammerdin.Build, Hammerdin.Class));
        Assert.False(Hammerdin.Preview);
        Assert.False(Profiles.FireSorceress.Preview);
    }

    [Fact]
    public void The_character_swings_zeal_in_melee_until_the_character_has_the_hammers_then_stands_where_they_spiral()
    {
        var provider = CharacterProfileProvider.Default;
        var before = provider.For(Character(12, skills: [(SkillId.Zeal, 1), (SkillId.Sacrifice, 1)]));
        Assert.Equal(CombatKind.Melee, before.Style.Kind);
        Assert.Equal(3, before.Style.AttackRange);
        Assert.False(before.Style.MeleeIsFallback);
        Assert.Equal([SkillId.Zeal, SkillId.Sacrifice], before.Skills.Attacks);
        Assert.Same(Hammerdin, before);

        var after = provider.For(Character(19, skills: [(SkillId.BlessedHammer, 2), (SkillId.Concentration, 2)]));
        Assert.Equal(CombatKind.Stationary, after.Style.Kind);
        Assert.Equal([SkillId.BlessedHammer, SkillId.Zeal, SkillId.Sacrifice], after.Skills.Attacks);
        // The same profile otherwise (a record copy at each ask since stage 69: no static cache of the variants).
        Assert.Equal(Hammerdin with { Style = after.Style, Skills = after.Skills }, after);
        Assert.Equal(after, provider.For(Character(30, skills: [(SkillId.BlessedHammer, 13)])));
        // Asked by their class alone, the first stage.
        Assert.Equal(CombatKind.Melee, provider.For(CharacterClass.Paladin).Style.Kind);
        // The Fire Sorceress has no phases: themselves whatever their skills.
        Assert.Same(Profiles.FireSorceress, Profiles.FireSorceress.AsPlayed(Character(30, skills: [(SkillId.BlessedHammer, 1)])));
    }

    [Fact]
    public void The_ranged_tactics_are_off_for_them_in_both_stages_and_their_positioning_is_melee_then_the_hammers()
    {
        var provider = CharacterProfileProvider.Default;
        var never = new ForCombatKinds(new NoTactic(), provider, ForCombatKinds.RangedKinds);
        Assert.False(never.AppliesTo(provider.For(Character(12, skills: [(SkillId.Zeal, 1)]))));
        Assert.False(never.AppliesTo(provider.For(Character(19, skills: [(SkillId.BlessedHammer, 1)]))));
        Assert.True(never.AppliesTo(Profiles.FireSorceress));
    }

    [Fact]
    public void Their_aura_is_the_best_the_character_has_points_in()
    {
        Assert.Null(Hammerdin.AuraFor(Character(1)));
        Assert.Equal(SkillId.Might, Hammerdin.AuraFor(Character(2, skills: [(SkillId.Might, 1)])));
        Assert.Equal(SkillId.HolyFire, Hammerdin.AuraFor(Character(8, skills: [(SkillId.Might, 1), (SkillId.HolyFire, 3)])));
        Assert.Equal(SkillId.Concentration, Hammerdin.AuraFor(Character(19, skills: [(SkillId.Might, 1), (SkillId.Concentration, 2)])));
        Assert.Null(Profiles.FireSorceress.AuraFor(Character(19, skills: [(SkillId.Might, 1)])));
    }

    [Fact]
    public void The_aura_is_held_again_out_of_town_when_it_is_not_their_right_skill_and_the_character_can_select_it()
    {
        var character = Character(8, skills: [(SkillId.Might, 1), (SkillId.HolyFire, 3), (SkillId.Zeal, 1)]);
        Assert.Equal(SkillId.HolyFire, ProfileBuffs.AuraDue(Hammerdin, character with { RightSkill = SkillId.Zeal }, _ => true));
        Assert.Null(ProfileBuffs.AuraDue(Hammerdin, character with { RightSkill = SkillId.HolyFire }, _ => true));
        Assert.Null(ProfileBuffs.AuraDue(Hammerdin, character with { Area = AreaId.RogueEncampment }, _ => true));
        Assert.Null(ProfileBuffs.AuraDue(Hammerdin, character, _ => false));
        Assert.Null(ProfileBuffs.AuraDue(Profiles.FireSorceress, character, _ => true));
    }

    [Fact]
    public void Vigor_is_their_aura_of_the_way_once_the_character_has_it()
    {
        var character = Character(19, skills: [(SkillId.BlessedHammer, 2), (SkillId.Concentration, 2), (SkillId.Vigor, 2)]);
        Assert.Equal(SkillId.Vigor, ProfileBuffs.TravelAuraOf(Hammerdin, character, _ => true));
        Assert.Null(ProfileBuffs.TravelAuraOf(Hammerdin, character with { Area = AreaId.RogueEncampment }, _ => true));
        Assert.Null(ProfileBuffs.TravelAuraOf(Hammerdin, Character(12, skills: [(SkillId.HolyFire, 5)]), _ => true));
        Assert.Null(ProfileBuffs.TravelAuraOf(Profiles.FireSorceress, character, _ => true));
    }

    [Fact]
    public void Zeal_is_played_from_its_one_point_beside_three_in_sacrifice()
    {
        static int Points(SkillId s) => s switch { SkillId.Zeal => 1, SkillId.Sacrifice => 3, _ => 0 };
        Assert.Equal([SkillId.Zeal, SkillId.Sacrifice], Hammerdin.Skills.Played(Points));
        // A point on the way to another skill is still no attack for the builds that do not say so.
        Assert.Equal([SkillId.FireArrow], new SkillTable([SkillId.PoisonJavelin, SkillId.FireArrow])
            .Played(s => s == SkillId.FireArrow ? 4 : 1));
    }

    [Fact]
    public void Holy_shield_is_due_from_24_once_the_character_has_it()
    {
        var shield = (SkillId.HolyShield, 1);
        Assert.Empty(ProfileBuffs.Due(Hammerdin, Character(23, skills: [shield]), _ => true));
        Assert.Equal([SkillId.HolyShield], ProfileBuffs.Due(Hammerdin, Character(24, skills: [shield]), _ => true).Select(b => b.Skill));
        Assert.Empty(ProfileBuffs.Due(Hammerdin, Character(24), _ => true));
    }

    [Fact]
    public void Every_skill_the_character_casts_is_bound_their_attacks_of_both_stages_the_shield_and_the_auras()
    {
        Assert.Equal(
            [SkillId.TomeOfTownPortal, SkillId.Zeal, SkillId.Sacrifice, SkillId.BlessedHammer, SkillId.HolyShield, SkillId.Concentration, SkillId.HolyFire, SkillId.Might, SkillId.AttackSkill, SkillId.Vigor, SkillId.Redemption],
            SkillTableAttack.SkillsToBind(Hammerdin, []));
        // The Fire Sorceress's list as before.
        Assert.Equal(SkillTableAttack.SkillsToBind(Profiles.FireSorceress, [SkillId.Teleport]).Skip(2).Take(11), Profiles.FireSorceress.Skills.Attacks);
    }

    [Fact]
    public void Their_attacks_are_on_the_left_button_and_the_auras_and_the_shield_on_the_right()
    {
        // (skills.txt's leftskill is 1 for each of these attacks, 0 for an aura.)
        Assert.All([SkillId.AttackSkill, SkillId.Zeal, SkillId.Sacrifice, SkillId.BlessedHammer], s => Assert.True(Hammerdin.OnLeft(s)));
        Assert.All([SkillId.Might, SkillId.HolyFire, SkillId.Concentration, SkillId.HolyShield, SkillId.TomeOfTownPortal], s => Assert.False(Hammerdin.OnLeft(s)));
        // A build that holds no aura casts with the right button, as ever.
        Assert.False(Profiles.FireSorceress.OnLeft(SkillId.FireBall));
        Assert.False(Profiles.FireSorceress.OnLeft(SkillId.AttackSkill));
    }

    [Fact]
    public void The_character_lives_on_mana_takes_the_holy_freeze_mercenary_and_leaves_magic_immunes_to_them()
    {
        Assert.True(Hammerdin.UsesMana);
        Assert.Equal([PotionType.Healing, PotionType.Healing, PotionType.Mana, PotionType.Mana], Hammerdin.Belt.Columns());
        foreach (var difficulty in Enum.GetValues<Difficulty>())
            Assert.Equal(MercenaryKind.Act2Defensive, Hammerdin.Mercenary.For(difficulty));
        Assert.Equal(AreaId.LutGholein, Hammerdin.Mercenary.HireIn);
        Assert.Equal(new ImmunityFallback(Mercenary: true), Hammerdin.Immunity);
        Assert.Empty(Hammerdin.MobilityManaReserve);
        Assert.Empty(Hammerdin.OwnGroundFire);
        Assert.Equal((3, 1.5), (Hammerdin.LifePerVitality, Hammerdin.ManaPerEnergy));
    }

    // ---- The respec ----

    [Fact]
    public void The_respec_is_asked_from_19_in_normal_only_the_den_of_evil_asked_last()
    {
        var respec = Hammerdin.Plan!.Respec!;
        Assert.Equal(QuestId.Act1DenOfEvil, respec.Reward);
        Assert.False(respec.Holds(Character(18), Difficulty.Normal));
        Assert.True(respec.Holds(Character(19), Difficulty.Normal));
        Assert.True(respec.Holds(Character(40), Difficulty.Normal));
        Assert.False(respec.Holds(Character(40), Difficulty.Nightmare));
        Assert.False(respec.Holds(Character(70), Difficulty.Hell));

        QuestId? asked = null;
        Assert.False(D2Dotnet.Automation.Activities.RespecActivity.Wanted(Hammerdin, Character(18), Difficulty.Normal, q => (asked = q) is not null));
        Assert.Null(asked);
        Assert.False(D2Dotnet.Automation.Activities.RespecActivity.Wanted(Hammerdin, Character(19), Difficulty.Normal, _ => false));
        Assert.True(D2Dotnet.Automation.Activities.RespecActivity.Wanted(Hammerdin, Character(19), Difficulty.Normal, q => (asked = q) is not null));
        Assert.Equal(QuestId.Act1DenOfEvil, asked);
    }

    [Fact]
    public void The_sorceress_s_respec_rule_is_unchanged_by_the_level_and_difficulty_rules()
    {
        var respec = Profiles.FireSorceress.Plan!.Respec!;
        Assert.Null(respec.AtLevel);
        Assert.Null(respec.OnlyOn);
        foreach (var difficulty in Enum.GetValues<Difficulty>())
        {
            for (var energy = 0; energy <= 100; energy += 5)
            {
                var character = Character(30) with { BaseStats = new StatList([new Stat(StatId.Level, 30), new Stat(StatId.Energy, energy)]) };
                Assert.Equal(energy > 45, respec.Holds(character, difficulty));
            }
        }
    }

    [Fact]
    public void Their_points_follow_the_plan_after_the_respec_once_it_was_used()
    {
        var plan = Hammerdin.Plan!;
        var after = plan.AfterRespec!;
        Assert.Same(plan, plan.Current(Difficulty.Normal, _ => false));
        Assert.Same(after, plan.Current(Difficulty.Normal, d => d == Difficulty.Normal));
        // On a later difficulty the Normal reset was used (it is asked in Normal only).
        Assert.Same(after, plan.Current(Difficulty.Nightmare, d => d == Difficulty.Normal));
        Assert.Same(after, plan.Current(Difficulty.Hell, _ => false));
        // A plan without one is itself, used or not.
        Assert.Same(Profiles.FireSorceress.Plan, Profiles.FireSorceress.Plan!.Current(Difficulty.Normal, _ => true));
    }

    // ---- The points, spent level by level ----

    /// <summary>
    /// A new Paladin's skill points, one a level and the Den of Evil's at 5, spent at each level as the plan asks (a point
    /// the game refuses, a skill at the most their level allows, waits, as the panel's click does), then the reset at 19 and
    /// the plan after it. Read with the game's skill table (the skills each needs first, the level each asks).
    /// </summary>
    [GoldenFact]
    public void The_skill_points_go_as_the_guides_level_them()
    {
        var bot = GoldenServices.At(GoldenMoments.All[0]);
        var data = bot.Get<GameDatabase>();
        var before = CharacterBuild.From(Hammerdin.Plan!);
        var after = CharacterBuild.From(Hammerdin.Plan!.AfterRespec!);
        var character = Character(1);
        var unspent = 0;
        var atLevel = new Dictionary<int, IReadOnlyDictionary<SkillId, SkillPoints>>();
        for (var level = 2; level <= 30; level++)
        {
            character = character with { Stats = new StatList([new Stat(StatId.Level, level)]) };
            unspent += level == 5 ? 2 : 1;
            if (level == 19)
            {
                // Akara's reset: every point back (18 levels and the Den of Evil's).
                character = character with { Skills = FrozenDictionary<SkillId, SkillPoints>.Empty };
                unspent = 19;
            }

            var build = level >= 19 ? after : before;
            while (unspent > 0 && bot.Points.NextSkill(build, character) is { } skill)
            {
                var points = character.Skills.TryGetValue(skill, out var p) ? p.Level : 0;
                // The game's limit: a skill's level is at most their level less its own, plus one.
                // (The game takes a skill\'s points one a level from its required one: never a point it would refuse.)
                Assert.True(points < level - data.Skills.Find(skill)!.RequiredLevel + 1, $"At level {level} the spender chose a point the game refuses: {skill} at {points}.");
                character = character with { Skills = character.Skills.Append(new(skill, new SkillPoints((ushort)(points + 1), 0, 0))).GroupBy(s => s.Key).ToFrozenDictionary(g => g.Key, g => g.Last().Value) };
                unspent--;
            }

            atLevel[level] = character.Skills;
        }

        int At(int level, SkillId skill) => atLevel[level].ContainsKey(skill) ? atLevel[level][skill].Level : 0;

        Assert.Equal(1, At(2, SkillId.Might));
        Assert.Equal(1, At(3, SkillId.Sacrifice));
        Assert.Equal(3, At(5, SkillId.Sacrifice));
        // Holy Fire from 6, a point a level (the Den of Evil's point waits for it).
        Assert.Equal(0, At(5, SkillId.HolyFire));
        Assert.Equal(1, At(6, SkillId.HolyFire));
        Assert.Equal(4, At(9, SkillId.HolyFire));
        // Those of 10 and 11 wait for Zeal and Charge at 12, then Holy Fire.
        Assert.Equal(4, At(11, SkillId.HolyFire));
        Assert.Equal((0, 0), (At(11, SkillId.Zeal), At(11, SkillId.Charge)));
        // (Charge needs Smite: three of the four points of 12 go to them, the fourth to Holy Fire; none left over.)
        Assert.Equal((1, 1, 1, 5), (At(12, SkillId.Zeal), At(12, SkillId.Charge), At(12, SkillId.Smite), At(12, SkillId.HolyFire)));
        Assert.Equal(11, At(18, SkillId.HolyFire));

        // After the reset at 19: the hammers and Concentration at their most for 19, Charge, Vigor and Blessed Aim.
        Assert.Equal(0, At(19, SkillId.HolyFire));
        Assert.Equal(0, At(19, SkillId.Zeal));
        Assert.Equal(2, At(19, SkillId.BlessedHammer));
        Assert.Equal(2, At(19, SkillId.Concentration));
        Assert.Equal(1, At(19, SkillId.Charge));
        Assert.True(At(19, SkillId.Vigor) >= 1);
        Assert.Equal(6, At(19, SkillId.BlessedAim));
        Assert.Equal(8, At(21, SkillId.BlessedAim));
        // Holy Shield at 24, Redemption at 30, the hammers up a point a level else.
        Assert.Equal(0, At(23, SkillId.HolyShield));
        Assert.Equal(1, At(24, SkillId.HolyShield));
        Assert.Equal((0, 1), (At(29, SkillId.Redemption), At(30, SkillId.Redemption)));
        Assert.Equal(At(25, SkillId.BlessedHammer) + 4, At(30, SkillId.BlessedHammer));
    }

    [GoldenFact]
    public void Their_stats_go_to_the_gear_s_strength_energy_at_12_and_13_then_vitality()
    {
        var bot = GoldenServices.At(GoldenMoments.All[0]);
        var before = CharacterBuild.From(Hammerdin.Plan!);
        // Strength past what any gear asks (the cap), so only the plan's own targets are read.
        MainPlayer At(int level, int energy) => Character(level) with
        {
            BaseStats = new StatList([new Stat(StatId.Level, level), new Stat(StatId.Strength, 160), new Stat(StatId.Energy, energy), new Stat(StatId.Vitality, 25)]),
            Stats = new StatList([new Stat(StatId.Level, level), new Stat(StatId.Strength, 160)]),
        };
        Assert.Equal(StatId.Vitality, bot.Points.NextStat(before, At(11, 15), default));
        Assert.Equal(StatId.Energy, bot.Points.NextStat(before, At(12, 15), default));
        Assert.Equal(StatId.Energy, bot.Points.NextStat(before, At(13, 24), default));
        Assert.Equal(StatId.Vitality, bot.Points.NextStat(before, At(14, 25), default));

        var after = CharacterBuild.From(Hammerdin.Plan!.AfterRespec!);
        var respecced = At(19, 15) with
        {
            BaseStats = new StatList([new Stat(StatId.Level, 19), new Stat(StatId.Strength, 25), new Stat(StatId.Energy, 15), new Stat(StatId.Vitality, 25)]),
            Stats = new StatList([new Stat(StatId.Level, 19), new Stat(StatId.Strength, 25)]),
        };
        // 18 points of Strength at the reset (43).
        Assert.Equal(StatId.Strength, bot.Points.NextStat(after, respecced));
    }

    // ---- The gear ----

    [GoldenFact]
    public void Their_gear_is_weighed_by_the_hammers_not_by_the_leveling_skills()
    {
        var needs = GearEvaluator.FromProfiles(GoldenGame.Install!.Data, CharacterProfileProvider.Default).NeedsOf(CharacterClass.Paladin);
        Assert.True(needs.Caster);
        Assert.Contains(SkillId.BlessedHammer, needs.Skills.Keys);
        Assert.DoesNotContain(SkillId.HolyFire, needs.Skills.Keys);
    }

    // A weapon's damage counts by the attack played now (skills.txt's SrcDam), not by what the build lives on later: a Hammerdin of level 4 with
    // Sacrifice, whose first Short Sword was worth as much as any weapon (run3941, 23 December 2026).
    [GoldenFact]
    public void A_better_weapon_counts_while_their_attack_swings_it()
    {
        var gear = GearEvaluator.FromProfiles(GoldenGame.Install!.Data, CharacterProfileProvider.Default);
        Item[] worn = [Weapon("ssd")];
        var young = Strong(Character(4, skills: [(SkillId.Sacrifice, 3), (SkillId.Might, 1)]));
        // The Spear's 3 to 15 for the Short Sword's 2 to 7: twice the damage, ln 2 of their life.
        Assert.InRange(gear.WeaponGain(young, Weapon("spr"), worn)!.Value, 0.6, 0.8);
        Assert.Equal(0, gear.WeaponGain(young, Weapon("ssd"), worn)!.Value, 3);
        // A Scepter, 6 to 11, in one hand: nearly as much, the shield kept.
        Assert.InRange(gear.WeaponGain(young, Weapon("scp"), worn)!.Value, 0.5, 0.8);

        // Once the hammers are thrown, no weapon's damage is in them; nor in a Sorceress's spells.
        Assert.Null(gear.WeaponGain(Strong(Character(19, skills: [(SkillId.BlessedHammer, 6), (SkillId.Zeal, 1)])), Weapon("spr"), worn));
        Assert.Null(gear.WeaponGain(Strong(Character(4, skills: [(SkillId.FireBolt, 3)]) with { Class = CharacterClass.Sorceress }), Weapon("spr"), worn));
    }

    [GoldenFact]
    public void An_archer_s_fire_counts_beside_the_bow_s_damage()
    {
        var gear = GearEvaluator.FromProfiles(GoldenGame.Install!.Data, CharacterProfileProvider.Default);
        GearNeeds Needs(int points) => gear.NeedsOf(Strong(Character(10, skills: [(SkillId.FireArrow, points)]) with { Class = CharacterClass.Amazon }));
        Assert.True(Needs(1).WeaponDamageLife > 0);
        Assert.True(Needs(10).AttackDamage > Needs(1).AttackDamage);
        // The more fire of its own, the less a better bow adds. (Bows: what shoots no arrow counts next to nothing for one.)
        double Gain(GearNeeds needs) => GearValue.WeaponDamage(Weapon("lbw"), needs, oneHand: false) - GearValue.WeaponDamage(Weapon("sbw"), needs, oneHand: false);
        Assert.True(Gain(Needs(1)) > 0);
        Assert.True(Gain(Needs(10)) < Gain(Needs(1)));
    }

    private static MainPlayer Strong(MainPlayer player) => player with
    {
        BaseStats = new StatList([new Stat(StatId.Level, player.Level), new Stat(StatId.Strength, 60), new Stat(StatId.Dexterity, 60)]),
    };

    private static Item Weapon(string code) => new()
    {
        Class = GoldenGame.Install!.Data.FindItem(code)!.Id, Info = GoldenGame.Install.Data.FindItem(code), Quality = ItemQuality.Normal, IsIdentified = true, Location = ItemLocation.Equipped,
    };

    private sealed class NoTactic : IFightTactic
    {
        public int Order => 0;

        public ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default) => ValueTask.FromResult(Try(context));

        public TacticResult Try(FightContext context) => TacticResult.Pass;
    }
}
