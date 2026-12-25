using System.Collections.Frozen;
using D2Dotnet.Automation.Build;
using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Automation.Tests.Session;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Characters;

/// <summary>
/// Stage 50 of the architecture's migration: <see cref="Profiles.AbyssWarlock"/>, the Warlock's build. Its decisions: Miasma Bolt
/// thrown from afar, Miasma Chains from its first point at 12, Abyss from its first at 30 (cast once, then the others while
/// it cools down); Blade Warp on the way to 18 (their blink, MovementTests); after the respec at 40 in Nightmare their best demon
/// kept up, one at a time; the bind list; the belt, mana, mercenary and immunity (a magic immune left to the mercenary); the
/// points and stats level by level. The live run is the stage's deferred check.
/// </summary>
public sealed class AbyssWarlockProfileTests
{
    private static CharacterProfile Warlock => Profiles.AbyssWarlock;

    private static GameDatabase Data => GoldenGame.Install!.Data;

    private static MainPlayer Character(int level = 10, AreaId area = AreaId.BloodMoor, params (SkillId Skill, int Points)[] skills) => new()
    {
        Class = CharacterClass.Warlock,
        IsMainPlayer = true,
        Name = "Ayla",
        Area = area,
        Position = new Point(100, 100),
        Stats = new StatList([new Stat(StatId.Level, level)]),
        BaseStats = new StatList([new Stat(StatId.Level, level)]),
        Skills = skills.ToFrozenDictionary(s => s.Skill, s => new SkillPoints((ushort)s.Points, 0, 0)),
    };

    private static Monster Demon(uint id, MonsterId kind, Point at) => new()
    {
        Id = new UnitId(id),
        Class = kind,
        Position = at,
        Stats = new StatList([new Stat(StatId.Life, 100)]),
    };

    // ---- The profile ----

    [Fact]
    public void The_warlock_plays_the_abyss_warlock_proven_live()
    {
        Assert.Same(Warlock, Profiles.Builtin[CharacterClass.Warlock]);
        Assert.Same(Warlock, CharacterProfileProvider.Default.For(CharacterClass.Warlock));
        Assert.Equal(("Abyss Warlock", CharacterClass.Warlock), (Warlock.Build, Warlock.Class));
        Assert.False(Warlock.Preview);
        Assert.Empty(Warlock.Auras);
        Assert.Empty(Warlock.Buffs);
        Assert.Empty(Warlock.FightBuffs);
        Assert.Null(Warlock.CorpseFollowUp);
        Assert.True(NewBuilds.Has(CharacterClass.Warlock));
        // Every one of the eight classes has a build of its own now.
        Assert.All(Enum.GetValues<CharacterClass>(), c => Assert.True(Profiles.Builtin.ContainsKey(c), $"{c} has no build."));
    }

    [Fact]
    public void The_character_throws_miasma_bolt_then_miasma_chains_from_12_then_abyss_from_30()
    {
        Assert.Equal(CombatKind.Ranged, Warlock.Style.Kind);
        Assert.True(Warlock.Style.MeleeIsFallback);
        Assert.Equal(20, Warlock.Style.CastRange);
        Assert.Equal([SkillId.MiasmaBolt], Warlock.Skills.Attacks);
        // Before Miasma Chains: the base table.
        Assert.Same(Warlock, Warlock.AsPlayed(Character(11, skills: [(SkillId.MiasmaBolt, 11)])));
        // From its first point: the chains, Miasma Bolt behind them.
        var chains = Warlock.AsPlayed(Character(12, skills: [(SkillId.MiasmaBolt, 11), (SkillId.MiasmaChains, 1)]));
        Assert.Equal([SkillId.MiasmaChains, SkillId.MiasmaBolt], chains.Skills.Attacks);
        Assert.Equal((CombatKind.Ranged, 20), (chains.Style.Kind, chains.Style.CastRange));
        // From Abyss's first point: Abyss first.
        var abyss = Warlock.AsPlayed(Character(30, skills: [(SkillId.MiasmaChains, 17), (SkillId.Abyss, 1)]));
        Assert.Equal([SkillId.Abyss, SkillId.MiasmaChains, SkillId.MiasmaBolt], abyss.Skills.Attacks);
        // The provider gives the phase the character plays.
        Assert.Equal([SkillId.MiasmaChains, SkillId.MiasmaBolt],
            CharacterProfileProvider.Default.For(Character(12, skills: [(SkillId.MiasmaChains, 1)])).Skills.Attacks);
        // The ranged tactics are theirs in every phase.
        var ranged = new ForCombatKinds(new NoTactic(), CharacterProfileProvider.Default, ForCombatKinds.RangedKinds);
        Assert.True(ranged.AppliesTo(Warlock));
        Assert.True(ranged.AppliesTo(chains));
        Assert.True(ranged.AppliesTo(abyss));
    }

    [GoldenFact]
    public void The_cooldowns_are_skills_txt_s_Abyss_and_Meteor_1_2_seconds_Blizzard_1_8_Frozen_Orb_1_Blade_Warp_0_8()
    {
        // (skills.txt's localdelay: 30, 30, 45 and 25 frames.)
        var traits = GoldenGame.Install!.Data.SkillTraits;
        Assert.Equal(TimeSpan.FromMilliseconds(1200), (traits.Find(SkillId.Abyss)?.Cooldown ?? TimeSpan.Zero));
        Assert.Equal(TimeSpan.FromMilliseconds(1200), (traits.Find(SkillId.Meteor)?.Cooldown ?? TimeSpan.Zero));
        Assert.Equal(TimeSpan.FromMilliseconds(1800), (traits.Find(SkillId.Blizzard)?.Cooldown ?? TimeSpan.Zero));
        Assert.Equal(TimeSpan.FromMilliseconds(1000), (traits.Find(SkillId.FrozenOrb)?.Cooldown ?? TimeSpan.Zero));
        Assert.Equal(TimeSpan.FromMilliseconds(800), traits.Find(SkillId.BladeWarp)?.Cooldown);
        Assert.Equal(TimeSpan.Zero, traits.Find(SkillId.Teleport)?.Cooldown);
    }

    [Fact]
    public void Every_skill_the_character_casts_is_bound_the_attacks_of_every_phase_and_their_demons()
    {
        Assert.Equal(
            [SkillId.TomeOfTownPortal, SkillId.MiasmaBolt, SkillId.MiasmaChains, SkillId.Abyss, SkillId.SummonDefiler, SkillId.SummonTainted,
                SkillId.SummonGoatman],
            SkillTableAttack.SkillsToBind(Warlock, []));
        // Blade Warp with their ways of moving.
        Assert.Contains(SkillId.BladeWarp, SkillTableAttack.SkillsToBind(Warlock, [SkillId.Teleport, SkillId.BladeWarp]));
    }

    [Fact]
    public void The_character_takes_the_act_2_might_mercenary_drinks_mana_and_leaves_a_magic_immune_to_them()
    {
        Assert.True(Warlock.UsesMana);
        Assert.Equal([PotionType.Healing, PotionType.Healing, PotionType.Mana, PotionType.Mana], Warlock.Belt.Columns());
        foreach (var difficulty in Enum.GetValues<Difficulty>())
            Assert.Equal(MercenaryKind.Act2Offensive, Warlock.Mercenary.For(difficulty));
        Assert.Equal(AreaId.LutGholein, Warlock.Mercenary.HireIn);
        Assert.Equal((null, null, true), (Warlock.Immunity.Secondary, Warlock.Immunity.AtCorpse, Warlock.Immunity.Mercenary));
        Assert.Empty(Warlock.Immunity.Skills);
        // A Blade Warp keeps the mana for one of each of their attacks.
        Assert.Equal([SkillId.MiasmaChains, SkillId.MiasmaBolt], Warlock.MobilityManaReserve);
        Assert.Empty(Warlock.OwnGroundFire);
        // Today's gear numbers, belt, caster flag and mercenary for a Warlock, kept.
        var old = Profiles.Generic(CharacterClass.Warlock);
        Assert.Equal((old.LifePerVitality, old.ManaPerEnergy, old.UsesMana), (Warlock.LifePerVitality, Warlock.ManaPerEnergy, Warlock.UsesMana));
        Assert.Equal(old.Belt, Warlock.Belt);
        Assert.Equal(old.Mercenary, Warlock.Mercenary);
    }

    [GoldenFact]
    public void Their_attacks_are_magic_and_blade_warp_is_their_class_skill_from_18_after_echoing_strike()
    {
        var traits = Data.SkillTraits;
        foreach (var skill in new[] { SkillId.MiasmaBolt, SkillId.MiasmaChains, SkillId.Abyss })
            Assert.Equal(StatId.MagicResist, traits.Find(skill)!.Resistance);
        // The chains and Abyss go on through what they hit, Miasma Bolt stops at the first; all three hit round where they land.
        Assert.False(traits.Find(SkillId.MiasmaBolt)!.Pierces);
        Assert.True(traits.Find(SkillId.MiasmaChains)!.Pierces);
        Assert.True(traits.Find(SkillId.Abyss)!.Pierces);
        Assert.All(new[] { SkillId.MiasmaBolt, SkillId.MiasmaChains, SkillId.Abyss }, s => Assert.True(traits.Find(s)!.Area));
        // Blade Warp: theirs, from 18, after Echoing Strike (after Levitate), with a melee weapon.
        var warp = Data.Skills.Find(SkillId.BladeWarp)!;
        Assert.Equal("war", warp.CharacterClass);
        Assert.Equal(18, warp.RequiredLevel);
        Assert.Equal(["mele"], WeaponSkills.WeaponsFor(Data, SkillId.BladeWarp));
        // No fire of theirs stays burning on the ground.
        var character = new[] { SkillId.MiasmaBolt, SkillId.MiasmaChains, SkillId.Abyss };
        Assert.DoesNotContain(Data.Missiles.Values, m => m.IsGroundFire && traits.OwnersOf(m.Name).Overlaps(character));
    }

    // ---- The demons ----

    [Fact]
    public void One_demon_is_kept_up_the_best_the_character_has_points_in()
    {
        // Before the respec the character has none.
        Assert.Empty(ProfileSummons.Due(Warlock, Character(30, skills: [(SkillId.MiasmaChains, 17)]), [], enemyNear: false, BuffMoment.Lapsed, _ => true));
        // A Goatman only: the Goatman.
        var goat = Character(40, skills: [(SkillId.SummonGoatman, 1)]);
        Assert.Equal([(SkillId.SummonGoatman, 1)], ProfileSummons.Due(Warlock, goat, [], false, BuffMoment.Lapsed, _ => true).Select(d => (d.Spec.Skill, d.Missing)));
        // All three: the Defiler, one of them.
        var all = Character(40, skills: [(SkillId.SummonGoatman, 1), (SkillId.SummonTainted, 1), (SkillId.SummonDefiler, 1)]);
        Assert.Equal([(SkillId.SummonDefiler, 1)], ProfileSummons.Due(Warlock, all, [], false, BuffMoment.Lapsed, _ => true).Select(d => (d.Spec.Skill, d.Missing)));
        // Any one of their demons standing near: none cast (a second would send the first away).
        foreach (var kind in new[] { MonsterId.WarlockGoatman, MonsterId.WarlockTainted, MonsterId.WarlockDefiler })
        {
            var demon = Demon(9, kind, new Point(103, 100));
            Assert.True(demon.IsPet);
            Assert.Empty(ProfileSummons.Due(Warlock, all, [demon], false, BuffMoment.Lapsed, _ => true));
            // Left far behind: not counted, a new one cast.
            Assert.Single(ProfileSummons.Due(Warlock, all, [demon with { Position = new Point(160, 100) }], false, BuffMoment.Lapsed, _ => true));
        }

        // An enemy near: not now, but before a boss; never in town; not without the mana.
        Assert.Empty(ProfileSummons.Due(Warlock, all, [], true, BuffMoment.Lapsed, _ => true));
        Assert.Single(ProfileSummons.Due(Warlock, all, [], true, BuffMoment.BeforeBoss, _ => true));
        Assert.Empty(ProfileSummons.Due(Warlock, all with { Area = AreaId.RogueEncampment }, [], false, BuffMoment.Lapsed, _ => true));
        Assert.Empty(ProfileSummons.Due(Warlock, all, [], false, BuffMoment.Lapsed, _ => false));
        // The skill cast is the one the character can cast: without the Defiler's mana, none (the spec is the Defiler's).
        Assert.Empty(ProfileSummons.Due(Warlock, all, [], false, BuffMoment.Lapsed, s => s != SkillId.SummonDefiler));
    }

    [Fact]
    public void A_summon_without_skills_cast_instead_is_as_before()
    {
        var spec = new SummonSpec(SkillId.ClayGolem) { Units = [MonsterId.ClayGolem] };
        Assert.Empty(spec.OrElse);
        Assert.Equal([SkillId.ClayGolem], spec.AllSkills);
        Assert.Equal([SkillId.SummonDefiler, SkillId.SummonTainted, SkillId.SummonGoatman], Warlock.Summons.Single().AllSkills);
    }

    // ---- The respec ----

    [Fact]
    public void The_respec_is_asked_from_40_in_nightmare_only()
    {
        var respec = Warlock.Plan!.Respec!;
        Assert.Equal(QuestId.Act1DenOfEvil, respec.Reward);
        Assert.False(respec.Holds(Character(39), Difficulty.Nightmare));
        Assert.True(respec.Holds(Character(40), Difficulty.Nightmare));
        Assert.False(respec.Holds(Character(40), Difficulty.Normal));
        Assert.False(respec.Holds(Character(70), Difficulty.Hell));
        var plan = Warlock.Plan!;
        Assert.Same(plan, plan.Current(Difficulty.Nightmare, _ => false));
        Assert.Same(plan.AfterRespec, plan.Current(Difficulty.Nightmare, d => d == Difficulty.Nightmare));
        Assert.Same(plan.AfterRespec, plan.Current(Difficulty.Hell, _ => false));
    }

    // ---- The gear ----

    [GoldenFact]
    public void Their_gear_is_weighed_as_a_caster_s_and_no_weapon_is_wanted()
    {
        var gear = GearEvaluator.FromProfiles(Data, CharacterProfileProvider.Default);
        Assert.True(gear.NeedsOf(CharacterClass.Warlock).Caster);
        Assert.Empty(gear.WeaponsWanted(Character(12, skills: [(SkillId.MiasmaChains, 1)])));
        Assert.Empty(gear.WeaponsWanted(Character(40, skills: [(SkillId.Abyss, 10)])));
    }

    // ---- The points, spent level by level ----

    /// <summary>
    /// A new Warlock's skill points, one a level, the Den of Evil's at 3, Radament's at 15, Izual's two at 21, Nightmare's
    /// Den of Evil at 33, Radament's at 36 and Izual's two at 39, spent as the plan asks (a point the game refuses, a skill at
    /// the most their level allows, waits, as the panel's click does), then the reset at 40 and the plan after it. Read with the
    /// game's skill table.
    /// </summary>
    [GoldenFact]
    public void The_skill_points_go_as_the_guide_levels_them_with_miasma_then_abyss_then_the_demons_and_sigils()
    {
        var bot = GoldenServices.At(GoldenMoments.All[0]);
        var data = bot.Get<GameDatabase>();
        var before = CharacterBuild.From(Warlock.Plan!);
        var after = CharacterBuild.From(Warlock.Plan!.AfterRespec!);
        var character = Character(1);
        var unspent = 0;
        var atLevel = new Dictionary<int, IReadOnlyDictionary<SkillId, SkillPoints>>();
        var left = new Dictionary<int, int>();
        for (var level = 2; level <= 41; level++)
        {
            character = character with { Stats = new StatList([new Stat(StatId.Level, level)]) };
            unspent += level switch { 3 or 15 or 33 or 36 => 2, 21 or 39 => 3, _ => 1 };
            if (level == 40)
            {
                // Akara's reset in Nightmare: every point back (39 levels, the two Dens of Evil, the two Radaments' and the
                // two Izuals' two).
                Assert.Equal(1, unspent);
                character = character with { Skills = FrozenDictionary<SkillId, SkillPoints>.Empty };
                unspent = 47;
            }

            var build = level >= 40 ? after : before;
            while (unspent > 0 && bot.Points.NextSkill(build, character) is { } skill)
            {
                var points = character.Skills.TryGetValue(skill, out var p) ? p.Level : 0;
                // (The game takes a skill's points one a level from its required one: never a point it would refuse.)
                Assert.True(points < level - data.Skills.Find(skill)!.RequiredLevel + 1, $"At level {level} the spender chose a point the game refuses: {skill} at {points}.");
                character = character with { Skills = character.Skills.Append(new(skill, new SkillPoints((ushort)(points + 1), 0, 0))).GroupBy(s => s.Key).ToFrozenDictionary(g => g.Key, g => g.Last().Value) };
                unspent--;
            }

            atLevel[level] = character.Skills;
            left[level] = unspent;
        }

        int At(int level, SkillId skill) => atLevel[level].ContainsKey(skill) ? atLevel[level][skill].Level : 0;

        // Miasma Bolt from 2 to 11 (the Den of Evil's point with it).
        Assert.Equal(1, At(2, SkillId.MiasmaBolt));
        Assert.Equal(3, At(3, SkillId.MiasmaBolt));
        Assert.Equal(11, At(11, SkillId.MiasmaBolt));
        Assert.Equal(0, left[11]);
        // Miasma Chains from 12 to 15, Sigil: Lethargy with Radament's point, Levitate, Echoing Strike and Blade Warp at 16,
        // 17 and 18.
        Assert.Equal(1, At(12, SkillId.MiasmaChains));
        Assert.Equal((4, 1), (At(15, SkillId.MiasmaChains), At(15, SkillId.SigilLethargy)));
        Assert.Equal(1, At(16, SkillId.Levitate));
        Assert.Equal(1, At(17, SkillId.EchoingStrike));
        Assert.Equal(0, At(17, SkillId.BladeWarp));
        Assert.Equal(1, At(18, SkillId.BladeWarp));
        // Miasma Chains to 11 by 23 (Izual's two with it), Enhanced Entropy at 24, Miasma Chains to 16 by 29.
        Assert.Equal(11, At(23, SkillId.MiasmaChains));
        Assert.Equal(1, At(24, SkillId.EnhancedEntropy));
        Assert.Equal(16, At(29, SkillId.MiasmaChains));
        // Miasma Chains' seventeenth at 30, Abyss's first at 31, the chains maxed with Nightmare's Den of Evil at 33.
        Assert.Equal(17, At(30, SkillId.MiasmaChains));
        Assert.Equal(1, At(31, SkillId.Abyss));
        Assert.Equal(20, At(33, SkillId.MiasmaChains));
        // Then Abyss: 10 at 39 (its most there), every point spent.
        Assert.Equal(10, At(39, SkillId.Abyss));
        Assert.Equal(0, left[39]);
        Assert.Equal(46, atLevel[39].Values.Sum(p => p.Level));

        // After the reset at 40: Miasma Bolt 3, Miasma Chains 20, Enhanced Entropy 2, Abyss 10, Levitate, Echoing Strike and
        // Blade Warp 1, a point in each demon and sigil: the 47 points, none left.
        Assert.Equal((3, 20, 2, 10), (At(40, SkillId.MiasmaBolt), At(40, SkillId.MiasmaChains), At(40, SkillId.EnhancedEntropy), At(40, SkillId.Abyss)));
        foreach (var one in new[]
                 {
                     SkillId.Levitate, SkillId.EchoingStrike, SkillId.BladeWarp, SkillId.SummonGoatman, SkillId.DemonicMastery,
                     SkillId.SummonTainted, SkillId.SummonDefiler, SkillId.BloodOath, SkillId.Consume, SkillId.SigilLethargy,
                     SkillId.SigilRancor, SkillId.SigilDeath,
                 })
            Assert.True(At(40, one) == 1, $"{one}: {At(40, one)} at 40.");
        Assert.Equal(47, atLevel[40].Values.Sum(p => p.Level));
        Assert.Equal(0, left[40]);
        // Then Abyss a point a level.
        Assert.Equal(11, At(41, SkillId.Abyss));
        Assert.Equal(0, left[41]);
    }

    [GoldenFact]
    public void Their_stats_go_to_dexterity_at_6_strength_at_7_and_8_and_from_19_the_rest_vitality_and_48_strength_35_dexterity_after_the_respec()
    {
        var bot = GoldenServices.At(GoldenMoments.All[0]);
        var before = CharacterBuild.From(Warlock.Plan!);
        MainPlayer With(int level, int strength, int dexterity) => Character(level) with
        {
            BaseStats = new StatList([new Stat(StatId.Level, level), new Stat(StatId.Strength, strength), new Stat(StatId.Dexterity, dexterity),
                new Stat(StatId.Vitality, 25), new Stat(StatId.Energy, 20)]),
            Stats = new StatList([new Stat(StatId.Level, level), new Stat(StatId.Strength, strength), new Stat(StatId.Dexterity, dexterity)]),
        };
        // Strength past what any gear asks where only the plan's own targets are read.
        Assert.Equal(StatId.Vitality, bot.Points.NextStat(before, With(2, 160, 20), default));
        Assert.Equal(StatId.Dexterity, bot.Points.NextStat(before, With(6, 160, 20), default));
        Assert.Equal(StatId.Strength, bot.Points.NextStat(before, With(7, 15, 25), default));
        Assert.Equal(StatId.Vitality, bot.Points.NextStat(before, With(9, 160, 25), default));
        Assert.Equal(StatId.Strength, bot.Points.NextStat(before, With(19, 25, 25), default));
        Assert.Equal(StatId.Vitality, bot.Points.NextStat(before, With(23, 160, 25), default));

        var after = CharacterBuild.From(Warlock.Plan!.AfterRespec!);
        Assert.Equal(StatId.Strength, bot.Points.NextStat(after, With(40, 15, 20), default));
        Assert.Equal(StatId.Dexterity, bot.Points.NextStat(after, With(40, 160, 20), default));
        Assert.Equal(StatId.Vitality, bot.Points.NextStat(after, With(40, 160, 160), default));
    }

    // ---- Fakes ----

    private sealed class NoTactic : IFightTactic
    {
        public int Order => 0;

        public ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default) => ValueTask.FromResult(Try(context));

        public TacticResult Try(FightContext context) => TacticResult.Pass;
    }
}
