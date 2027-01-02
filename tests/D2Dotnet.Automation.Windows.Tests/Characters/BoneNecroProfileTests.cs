using D2Dotnet.Data;
using System.Collections.Frozen;
using D2Dotnet.Automation.Build;
using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Game;
using D2Dotnet.Maps;

namespace D2Dotnet.Automation.Tests.Characters;

/// <summary>
/// Stage 45 of the architecture's migration: <see cref="Profiles.BoneNecro"/>, the Necromancer's build. Its decisions: the attack
/// table (Teeth, then Bone Spear once it has its points), Bone Armor and the Clay Golem kept up, the corpse blown up among
/// the monsters (<see cref="CorpseExplosionFollowUp.Pick"/>) and beside a magic immune (the immunity's order), the bind
/// list, the respec at 26 in Nightmare and the plan after it, the points as the plan spends them level by level (the
/// game's skill table, the reset at 26), the stats, the belt and the mercenary. The live run is the stage's deferred check.
/// </summary>
public sealed class BoneNecroProfileTests
{
    private static CharacterProfile Necro => Profiles.BoneNecro;

    private static readonly Point At = new(100, 100);

    private static MainPlayer Character(int level = 10, AreaId area = AreaId.BloodMoor, params (SkillId Skill, int Points)[] skills) => new()
    {
        Class = CharacterClass.Necromancer,
        IsMainPlayer = true,
        Name = "Ayla",
        Area = area,
        Position = At,
        Stats = new StatList([new Stat(StatId.Level, level), new Stat(StatId.Life, 100), new Stat(StatId.MaxLife, 100)]),
        BaseStats = new StatList([new Stat(StatId.Level, level), new Stat(StatId.Energy, 25)]),
        Skills = skills.ToFrozenDictionary(s => s.Skill, s => new SkillPoints((ushort)s.Points, 0, 0)),
    };

    private static Monster Foe(uint id, Point at, MonsterType type = MonsterType.Normal) => new()
    {
        Id = new UnitId(id),
        Class = MonsterId.Zombie,
        Type = type,
        Position = at,
        Mode = 1,
        Stats = new StatList([new Stat(StatId.Life, 100), new Stat(StatId.MaxLife, 100)]),
    };

    private static Monster Corpse(uint id, Point at, uint mode = CorpseExplosionFollowUp.DeadMode) => new()
    {
        Id = new UnitId(id),
        Class = MonsterId.Zombie,
        Position = at,
        Mode = mode,
    };

    // ---- The profile ----

    [Fact]
    public void The_necromancer_plays_the_bone_necromancer_proven_live()
    {
        Assert.Same(Necro, Profiles.Builtin[CharacterClass.Necromancer]);
        Assert.Same(Necro, CharacterProfileProvider.Default.For(CharacterClass.Necromancer));
        Assert.Same(Necro, CharacterProfileProvider.Default.For(Character(30, skills: [(SkillId.BoneSpear, 9)])));
        Assert.Equal(("Bone Necromancer", CharacterClass.Necromancer), (Necro.Build, Necro.Class));
        Assert.False(Necro.Preview);
        Assert.Empty(Necro.Phases);
        Assert.Empty(Necro.Auras);
    }

    [Fact]
    public void The_character_fights_from_afar_with_bone_spear_then_teeth_and_the_ranged_tactics_are_on()
    {
        Assert.Equal(CombatKind.Ranged, Necro.Style.Kind);
        Assert.Equal(20, Necro.Style.CastRange);
        Assert.True(Necro.Style.MeleeIsFallback);
        Assert.Equal([SkillId.BoneSpear, SkillId.Teeth], Necro.Skills.Attacks);
        Assert.True(new ForCombatKinds(new NoTactic(), CharacterProfileProvider.Default, ForCombatKinds.RangedKinds).AppliesTo(Necro));
    }

    [Fact]
    public void Bone_armor_is_due_once_the_character_has_a_point_in_it_out_of_town()
    {
        Assert.Empty(ProfileBuffs.Due(Necro, Character(13), _ => true));
        Assert.Equal([SkillId.BoneArmor], ProfileBuffs.Due(Necro, Character(14, skills: [(SkillId.BoneArmor, 1)]), _ => true).Select(b => b.Skill));
        Assert.Equal(StateId.BoneArmor, Necro.Buffs[0].State);
        Assert.Empty(ProfileBuffs.Due(Necro, Character(14, AreaId.RogueEncampment, (SkillId.BoneArmor, 1)), _ => true));
        Assert.Empty(ProfileBuffs.Due(Necro, Character(14, skills: [(SkillId.BoneArmor, 1)]), _ => false));
    }

    [Fact]
    public void The_clay_golem_is_cast_while_none_of_theirs_stands_near()
    {
        var character = Character(6, skills: [(SkillId.ClayGolem, 1)]);
        Assert.Single(ProfileSummons.Due(Necro, character, [], enemyNear: false, BuffMoment.Lapsed, _ => true));
        Assert.Empty(ProfileSummons.Due(Necro, Character(6), [], enemyNear: false, BuffMoment.Lapsed, _ => true));
        var golem = Foe(9, new Point(103, 100)) with { Class = MonsterId.ClayGolem };
        Assert.True(golem.IsPet);
        Assert.Empty(ProfileSummons.Due(Necro, character, [golem], enemyNear: false, BuffMoment.Lapsed, _ => true));
        // Further than 40 from them: not counted, a new one cast.
        Assert.Single(ProfileSummons.Due(Necro, character, [golem with { Position = new Point(150, 100) }], enemyNear: false, BuffMoment.Lapsed, _ => true));
        // An enemy near: not now, but before a boss.
        Assert.Empty(ProfileSummons.Due(Necro, character, [], enemyNear: true, BuffMoment.Lapsed, _ => true));
        Assert.Single(ProfileSummons.Due(Necro, character, [], enemyNear: true, BuffMoment.BeforeBoss, _ => true));
    }

    [Fact]
    public void Every_skill_the_character_casts_is_bound_their_attacks_bone_armor_the_golem_corpse_explosion_and_the_curses()
    {
        Assert.Equal(
            [SkillId.TomeOfTownPortal, SkillId.BoneSpear, SkillId.Teeth, SkillId.BoneArmor, SkillId.ClayGolem, SkillId.CorpseExplosion, SkillId.IronMaiden, SkillId.BonePrison, SkillId.AmplifyDamage],
            SkillTableAttack.SkillsToBind(Necro, []));
        // The Fire Sorceress's and the Hammerdin's lists as before (no corpse skill; the Sorceress's wand's Lower Resist since 2026-12-16).
        Assert.Equal([SkillId.Teleport, SkillId.TomeOfTownPortal, .. Profiles.FireSorceress.Skills.Attacks, SkillId.FrozenArmor, SkillId.LowerResist, SkillId.StaticField],
            SkillTableAttack.SkillsToBind(Profiles.FireSorceress, [SkillId.Teleport]));
        Assert.Equal(
            [SkillId.TomeOfTownPortal, SkillId.Zeal, SkillId.Sacrifice, SkillId.BlessedHammer, SkillId.HolyShield, SkillId.Concentration, SkillId.HolyFire, SkillId.Might, SkillId.AttackSkill, SkillId.Vigor, SkillId.Redemption],
            SkillTableAttack.SkillsToBind(Profiles.Hammerdin, []));
    }

    [Fact]
    public void The_character_lives_on_mana_takes_the_defensive_mercenary_and_keeps_no_teleport_mana()
    {
        Assert.True(Necro.UsesMana);
        Assert.Equal([PotionType.Healing, PotionType.Healing, PotionType.Mana, PotionType.Mana], Necro.Belt.Columns());
        foreach (var difficulty in Enum.GetValues<Difficulty>())
            Assert.Equal(MercenaryKind.Act2Defensive, Necro.Mercenary.For(difficulty));
        Assert.Equal(AreaId.LutGholein, Necro.Mercenary.HireIn);
        Assert.Empty(Necro.MobilityManaReserve);
        Assert.Empty(Necro.OwnGroundFire);
        Assert.Equal((2, 2), (Necro.LifePerVitality, Necro.ManaPerEnergy));
        // Today's answers for a Necromancer, kept: the mercenary, the belt, the caster flag and the gear's numbers.
        var old = Profiles.Generic(CharacterClass.Necromancer);
        Assert.Equal((old.Mercenary, old.Belt, old.UsesMana, old.LifePerVitality, old.ManaPerEnergy),
            (Necro.Mercenary, Necro.Belt, Necro.UsesMana, Necro.LifePerVitality, Necro.ManaPerEnergy));
    }

    // ---- The corpse ----

    [Fact]
    public void The_blast_reaches_four_subtiles_and_half_a_subtile_more_a_level()
    {
        Assert.Equal(4, CorpseExplosionFollowUp.Radius(1));
        Assert.Equal(4, CorpseExplosionFollowUp.Radius(0));
        Assert.Equal(8.5, CorpseExplosionFollowUp.Radius(10));
        Assert.Equal(13.5, CorpseExplosionFollowUp.Radius(20));
    }

    [Fact]
    public void A_corpse_is_blown_up_where_its_blast_catches_two_monsters_or_an_elite()
    {
        var used = new HashSet<UnitId>();
        var near = Corpse(50, new Point(110, 100));
        var far = Corpse(51, new Point(130, 100));
        // One normal monster beside it: not worth the cast.
        Assert.Null(CorpseExplosionFollowUp.Pick([near], [Foe(1, new Point(111, 100))], At, 4, 20, used));
        // Two: blown up.
        var two = new[] { Foe(1, new Point(111, 100)), Foe(2, new Point(110, 102)) };
        var pick = CorpseExplosionFollowUp.Pick([near], two, At, 4, 20, used);
        Assert.Equal(near, pick?.Corpse);
        Assert.Equal(2, pick?.Caught.Count);
        // One elite is enough.
        Assert.Equal(near, CorpseExplosionFollowUp.Pick([near], [Foe(3, new Point(111, 100), MonsterType.Champion)], At, 4, 20, used)?.Corpse);
        // Out of their cast range, or already used: none.
        Assert.Null(CorpseExplosionFollowUp.Pick([far], [Foe(1, new Point(131, 100)), Foe(2, new Point(130, 101))], At, 4, 20, used));
        Assert.Null(CorpseExplosionFollowUp.Pick([near], two, At, 4, 20, new HashSet<UnitId> { near.Id }));
        // One still dying (mode 0): not yet.
        Assert.Null(CorpseExplosionFollowUp.Pick([Corpse(52, new Point(110, 100), mode: 0)], two, At, 4, 20, used));
        // Monsters beyond the blast are not counted.
        Assert.Null(CorpseExplosionFollowUp.Pick([near], [Foe(1, new Point(115, 100)), Foe(2, new Point(110, 105))], At, 4, 20, used));
    }

    [Fact]
    public void The_corpse_catching_the_most_is_taken_the_nearest_on_a_tie()
    {
        var used = new HashSet<UnitId>();
        var a = Corpse(50, new Point(110, 100));
        var b = Corpse(51, new Point(115, 100));
        var c = Corpse(52, new Point(105, 100));
        var pack = new[] { Foe(1, new Point(115, 101)), Foe(2, new Point(116, 100)), Foe(3, new Point(114, 100)) };
        Assert.Equal(b, CorpseExplosionFollowUp.Pick([a, b], pack, At, 4, 20, used)?.Corpse);
        // As many caught by both: the nearer them.
        var two = new[] { Foe(1, new Point(107, 100)), Foe(2, new Point(108, 100)) };
        Assert.Equal(c, CorpseExplosionFollowUp.Pick([a, c], two, At, 4, 20, used)?.Corpse);
    }

    [Fact]
    public void Beside_an_immune_monster_a_corpse_whose_blast_catches_it_is_enough()
    {
        var used = new HashSet<UnitId>();
        var immune = Foe(7, new Point(111, 100));
        var corpse = Corpse(50, new Point(110, 100));
        Assert.Equal(corpse, CorpseExplosionFollowUp.Pick([corpse], [immune], At, 4, 20, used, near: immune)?.Corpse);
        // A corpse whose blast misses it: none, however many others it catches.
        var others = new[] { immune, Foe(1, new Point(118, 100)), Foe(2, new Point(117, 100)) };
        Assert.Null(CorpseExplosionFollowUp.Pick([Corpse(52, new Point(118, 101))], others, At, 3, 20, used, near: immune));
    }

    [Fact]
    public void A_magic_immune_gets_a_corpse_beside_it_then_amplify_damage_once_a_fight_then_the_mercenary()
    {
        Assert.Equal(SkillId.CorpseExplosion, Necro.Immunity.AtCorpse);
        Assert.Equal([SkillId.AmplifyDamage], Necro.Immunity.Curses);
        Assert.True(Necro.Immunity.Mercenary);
        Assert.Equal([SkillId.CorpseExplosion, SkillId.AmplifyDamage], Necro.Immunity.Skills);

        var target = Foe(1, new Point(105, 100));
        var corpse = Corpse(50, new Point(106, 100));
        var character = Character(20, skills: [(SkillId.CorpseExplosion, 3), (SkillId.AmplifyDamage, 1), (SkillId.BoneSpear, 3)]);
        var policy = new ProfileImmunityPolicy(null, null, (_, _) => corpse);
        var context = Context(character, target);
        Assert.Equal(new ImmunityPlan(ImmunityAction.Cast, SkillId.CorpseExplosion) { Corpse = corpse }, policy.Plan(context, target));
        // No corpse beside it: the curse, once a fight; then the mercenary.
        var noCorpse = new ProfileImmunityPolicy(null, null, (_, _) => null);
        Assert.Equal(new ImmunityPlan(ImmunityAction.Cast, SkillId.AmplifyDamage, IsCurse: true), noCorpse.Plan(context, target));
        context.Session.ImmunityCurses.Add(SkillId.AmplifyDamage);
        Assert.Equal(ImmunityPlan.Mercenary, noCorpse.Plan(context, target));
        // Without the mana for Corpse Explosion: no corpse asked for.
        var asked = false;
        var dry = new ProfileImmunityPolicy((_, s) => s != SkillId.CorpseExplosion, null, (_, _) => { asked = true; return corpse; });
        Assert.Equal(ImmunityPlan.Mercenary, dry.Plan(context, target));
        Assert.False(asked);
        // Before their first point in it (level 16): the curse, then the mercenary.
        Assert.Equal(new ImmunityPlan(ImmunityAction.Cast, SkillId.AmplifyDamage, IsCurse: true),
            policy.Plan(Context(Character(16, skills: [(SkillId.AmplifyDamage, 1), (SkillId.Teeth, 10)]), target), target));
        // The other builds never ask for a corpse.
        Assert.Null(Profiles.FireSorceress.Immunity.AtCorpse);
        Assert.Null(Profiles.Hammerdin.Immunity.AtCorpse);
        Assert.Null(Profiles.FireSorceress.CorpseFollowUp);
        Assert.Null(Profiles.Hammerdin.CorpseFollowUp);
    }

    [Fact]
    public async Task Their_corpse_skill_is_corpse_explosion_and_the_chain_asks_each_rule_in_turn()
    {
        Assert.Equal(SkillId.CorpseExplosion, Necro.CorpseFollowUp);
        var first = new Stub(allows: true, casts: false);
        var second = new Stub(allows: false, casts: true);
        var third = new Stub(allows: true, casts: true);
        var chain = new AttackTacticsChain(first, second, third);
        Assert.False(chain.Allows(SkillId.Teeth, null));
        Assert.True(new AttackTacticsChain(first, third).Allows(SkillId.Teeth, null));
        Assert.True((await chain.BeforeAttackAsync(Character())));
        // The first that casts does; the rest are not asked.
        Assert.Equal((1, 1, 0), (first.Asked, second.Asked, third.Asked));
        Assert.False((await new AttackTacticsChain(first).BeforeAttackAsync(Character())));
    }

    // ---- The respec ----

    [Fact]
    public void The_respec_is_asked_from_24_in_normal_only_the_den_of_evil_asked_last()
    {
        var respec = Necro.Plan!.Respec!;
        Assert.Equal(QuestId.Act1DenOfEvil, respec.Reward);
        Assert.False(respec.Holds(Character(23), Difficulty.Normal));
        Assert.True(respec.Holds(Character(24), Difficulty.Normal));
        Assert.True(respec.Holds(Character(30), Difficulty.Normal));
        Assert.False(respec.Holds(Character(40), Difficulty.Nightmare));
        Assert.False(respec.Holds(Character(70), Difficulty.Hell));

        QuestId? asked = null;
        Assert.False(D2Dotnet.Automation.Activities.RespecActivity.Wanted(Necro, Character(23), Difficulty.Normal, q => (asked = q) is not null));
        Assert.Null(asked);
        Assert.False(D2Dotnet.Automation.Activities.RespecActivity.Wanted(Necro, Character(24), Difficulty.Normal, _ => false));
        Assert.True(D2Dotnet.Automation.Activities.RespecActivity.Wanted(Necro, Character(24), Difficulty.Normal, q => (asked = q) is not null));
        Assert.Equal(QuestId.Act1DenOfEvil, asked);
    }

    [Fact]
    public void Their_points_follow_the_plan_after_the_respec_once_it_was_used_in_normal()
    {
        var plan = Necro.Plan!;
        var after = plan.AfterRespec!;
        Assert.Same(plan, plan.Current(Difficulty.Normal, _ => false));
        Assert.Same(after, plan.Current(Difficulty.Normal, d => d == Difficulty.Normal));
        Assert.Same(after, plan.Current(Difficulty.Nightmare, _ => false));
        Assert.Same(after, plan.Current(Difficulty.Hell, _ => false));
    }

    // ---- The points, spent level by level ----

    /// <summary>
    /// A new Necromancer's skill points, one a level, the Den of Evil's at 5, Radament's at 15 and Izual's two at 21, spent
    /// at each level as the plan asks (a point the game refuses, a skill at the most their level allows, waits, as the
    /// panel's click does), then the reset at 24 and the plan after it. Read with the game's skill table (the skills each
    /// needs first, the level each asks).
    /// </summary>
    [GoldenFact]
    public void The_skill_points_go_as_the_guides_level_them()
    {
        var bot = GoldenServices.At(GoldenMoments.All[0]);
        var data = bot.Get<GameDatabase>();
        var before = CharacterBuild.From(Necro.Plan!);
        var after = CharacterBuild.From(Necro.Plan!.AfterRespec!);
        var character = Character(1);
        var unspent = 0;
        var atLevel = new Dictionary<int, IReadOnlyDictionary<SkillId, SkillPoints>>();
        for (var level = 2; level <= 30; level++)
        {
            character = character with { Stats = new StatList([new Stat(StatId.Level, level)]) };
            unspent += level switch { 5 or 15 => 2, 21 => 3, _ => 1 };
            if (level == 24)
            {
                // Akara's reset: every point back (23 levels, the Den of Evil's, Radament's and Izual's two).
                character = character with { Skills = FrozenDictionary<SkillId, SkillPoints>.Empty };
                unspent = 27;
            }

            var build = level >= 24 ? after : before;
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

        // Teeth from 2, with the Den of Evil's point (the Clay Golem cannot take one before 6).
        Assert.Equal(1, At(2, SkillId.Teeth));
        Assert.Equal(5, At(5, SkillId.Teeth));
        Assert.Equal(0, At(5, SkillId.ClayGolem));
        Assert.Equal(1, At(6, SkillId.ClayGolem));
        Assert.Equal(9, At(10, SkillId.Teeth));
        Assert.Equal(1, At(11, SkillId.AmplifyDamage));
        Assert.Equal(1, At(12, SkillId.IronMaiden));
        Assert.Equal(10, At(13, SkillId.Teeth));
        Assert.Equal((0, 1), (At(13, SkillId.BoneArmor), At(14, SkillId.BoneArmor)));
        // Bone Wall with Radament's point and 15 and 16, Corpse Explosion at 17, Bone Spear from 18.
        Assert.Equal(2, At(15, SkillId.BoneWall));
        Assert.Equal(3, At(16, SkillId.BoneWall));
        Assert.Equal(1, At(17, SkillId.CorpseExplosion));
        Assert.Equal((1, 3), (At(18, SkillId.BoneSpear), At(20, SkillId.BoneSpear)));
        Assert.Equal(4, At(21, SkillId.CorpseExplosion));
        Assert.Equal(6, At(23, SkillId.CorpseExplosion));

        // After the reset at 24: Corpse Explosion 6, Bone Spear and Bone Prison at their most for 24, the skills they need on
        // the way, the golem, the two curses and the rest into Bone Wall: every point spent.
        Assert.Equal(6, At(24, SkillId.CorpseExplosion));
        Assert.Equal((7, 1), (At(24, SkillId.BoneSpear), At(24, SkillId.BonePrison)));
        Assert.Equal((1, 1, 1), (At(24, SkillId.Teeth), At(24, SkillId.BoneArmor), At(24, SkillId.ClayGolem)));
        Assert.Equal((1, 1), (At(24, SkillId.AmplifyDamage), At(24, SkillId.IronMaiden)));
        Assert.Equal(8, At(24, SkillId.BoneWall));
        Assert.Equal(27, atLevel[24].Values.Sum(p => p.Level));
        // Then Bone Spear a point a level.
        Assert.Equal(13, At(30, SkillId.BoneSpear));
    }

    [GoldenFact]
    public void Their_stats_go_to_energy_at_2_and_3_strength_at_12_and_from_17_then_vitality()
    {
        var bot = GoldenServices.At(GoldenMoments.All[0]);
        var before = CharacterBuild.From(Necro.Plan!);
        MainPlayer With(int level, int strength, int energy) => Character(level) with
        {
            BaseStats = new StatList([new Stat(StatId.Level, level), new Stat(StatId.Strength, strength), new Stat(StatId.Energy, energy), new Stat(StatId.Vitality, 25)]),
            Stats = new StatList([new Stat(StatId.Level, level), new Stat(StatId.Strength, strength)]),
        };
        // Strength past what any gear asks (the cap), so only the plan's own targets are read.
        Assert.Equal(StatId.Energy, bot.Points.NextStat(before, With(2, 160, 25), default));
        Assert.Equal(StatId.Energy, bot.Points.NextStat(before, With(3, 160, 34), default));
        Assert.Equal(StatId.Vitality, bot.Points.NextStat(before, With(4, 160, 35), default));
        Assert.Equal(StatId.Vitality, bot.Points.NextStat(before, With(16, 160, 35), default));
        // The bursts: to 25 from 12, to 47 from 17.
        Assert.Equal(StatId.Strength, bot.Points.NextStat(before, With(12, 20, 35), default));
        Assert.Equal(StatId.Strength, bot.Points.NextStat(before, With(17, 40, 35), default));

        var after = CharacterBuild.From(Necro.Plan!.AfterRespec!);
        Assert.Equal(StatId.Vitality, bot.Points.NextStat(after, With(26, 160, 35), default));
    }

    // ---- The gear ----

    [GoldenFact]
    public void Their_gear_is_weighed_by_bone_spear_as_a_caster()
    {
        var needs = GearEvaluator.FromProfiles(GoldenGame.Install!.Data, CharacterProfileProvider.Default).NeedsOf(CharacterClass.Necromancer);
        Assert.True(needs.Caster);
        Assert.Contains(SkillId.BoneSpear, needs.Skills.Keys);
    }

    // ---- Helpers ----

    private static FightContext Context(MainPlayer player, Monster target)
    {
        var now = new DateTime(2026, 12, 11, 12, 0, 0, DateTimeKind.Utc);
        return new FightContext(new FightSession(target.Id, target, "Zombie", now, now.AddSeconds(12)), player, target, Open);
    }

    private static MapGrid Open() =>
        new(new MapLevel { Id = AreaId.BloodMoor, Bounds = new Rect(0, 0, 40, 40), Collision = new CollisionMap(200, 200, new ushort[200 * 200]) });

    private sealed class NoTactic : IFightTactic
    {
        public int Order => 0;

        public ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default) => ValueTask.FromResult(Try(context));

        public TacticResult Try(FightContext context) => TacticResult.Pass;
    }

    private sealed class Stub(bool allows, bool casts) : IAttackTactics
    {
        public int Asked { get; private set; }

        public bool Allows(SkillId skill, Monster? target) => allows;

        public Task<bool> BeforeAttackAsync(MainPlayer player, CancellationToken cancellationToken = default) => Task.FromResult(BeforeAttack(player));

        public bool BeforeAttack(MainPlayer player)
        {
            Asked++;
            return casts;
        }
    }
}
