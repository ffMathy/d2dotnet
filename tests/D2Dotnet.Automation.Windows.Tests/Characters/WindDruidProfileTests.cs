using System.Collections.Frozen;
using D2Dotnet.Automation.Build;
using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Tests.Combat;
using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Automation.Tests.Session;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Characters;

/// <summary>
/// Stage 48 of the architecture's migration: <see cref="Profiles.WindDruid"/>, the Druid's build. Its decisions: ranged, Firestorm
/// (Molten Boulder behind it), then Fissure from its first point, then Tornado after the respec at 38 in Nightmare; the cast
/// range of each phase; Cyclone Armor kept up and Hurricane cast as a fight begins (<see cref="FightBuffs"/>); the bind
/// list; the belt, mana, mercenary and immunity; Molten Boulder's trail of fire theirs; the points and stats level by level.
/// The live run is the stage's deferred check.
/// </summary>
public sealed class WindDruidProfileTests
{
    private static CharacterProfile Druid => Profiles.WindDruid;

    private static GameDatabase Data => GoldenGame.Install!.Data;

    private static MainPlayer Character(int level = 10, AreaId area = AreaId.BloodMoor, params (SkillId Skill, int Points)[] skills) => new()
    {
        Class = CharacterClass.Druid,
        IsMainPlayer = true,
        Name = "Ayla",
        Area = area,
        Position = new Point(100, 100),
        Stats = new StatList([new Stat(StatId.Level, level)]),
        BaseStats = new StatList([new Stat(StatId.Level, level)]),
        Skills = skills.ToFrozenDictionary(s => s.Skill, s => new SkillPoints((ushort)s.Points, 0, 0)),
    };

    // ---- The profile ----

    [Fact]
    public void The_druid_plays_the_wind_druid_proven_live()
    {
        Assert.Same(Druid, Profiles.Builtin[CharacterClass.Druid]);
        Assert.Same(Druid, CharacterProfileProvider.Default.For(CharacterClass.Druid));
        Assert.Equal(("Wind Druid", CharacterClass.Druid), (Druid.Build, Druid.Class));
        Assert.False(Druid.Preview);
        Assert.Empty(Druid.Auras);
        // The Oak Sage's life, and the Grizzly and the wolves to hold what runs at them: as many as the game lets stand.
        Assert.Equal([(SkillId.OakSage, 1), (SkillId.SummonGrizzly, 1), (SkillId.SummonDireWolf, 3), (SkillId.SummonSpiritWolf, 5)], Druid.Summons.Select(s => (s.Skill, s.Count)));
        Assert.Equal([MonsterId.OakSage, MonsterId.DruBear, MonsterId.DruFenris, MonsterId.DruSpiritWolf], Druid.Summons.SelectMany(s => s.Units));
        Assert.Null(Druid.CorpseFollowUp);
        Assert.True(NewBuilds.Has(CharacterClass.Druid));
    }

    // (A Necromancer of level 1 kept away from the Fallen they had to hit, run3890 and run3891, 23 December 2026.)
    [Fact]
    public void Before_the_first_skill_point_a_caster_fights_at_arms_length()
    {
        foreach (var profile in new[] { Druid, Profiles.BoneNecro, Profiles.FireSorceress })
        {
            Assert.Equal(CombatKind.Melee, profile.AsPlayed(Character(1)).Style.Kind);
            // With a skill (one the game gives at level 0 among them), or with the points reset later on, it is played from afar.
            Assert.Same(profile, profile.AsPlayed(Character(1, skills: [(profile.Skills.Attacks[^1], 0)])));
            Assert.Same(profile, profile.AsPlayed(Character(26)));
        }

        // No build to wait for: as ever.
        Assert.Same(NoBuild, NoBuild.AsPlayed(Character(1)));
    }

    private static readonly CharacterProfile NoBuild = Profiles.Generic(CharacterClass.Druid);

    [Fact]
    public void The_character_casts_firestorm_from_close_then_fissure_from_12_then_tornado_after_the_respec()
    {
        Assert.Equal(CombatKind.Ranged, Druid.Style.Kind);
        Assert.True(Druid.Style.MeleeIsFallback);
        Assert.Equal(8, Druid.Style.CastRange);
        Assert.Equal([SkillId.Firestorm, SkillId.MoltenBoulder], Druid.Skills.Attacks);
        // Before Fissure: the base table.
        Assert.Same(Druid, Druid.AsPlayed(Character(8, skills: [(SkillId.Firestorm, 6), (SkillId.MoltenBoulder, 2)])));
        // From its first point: Fissure first, Firestorm and Molten Boulder behind it, from further off.
        var fissure = Druid.AsPlayed(Character(12, skills: [(SkillId.Firestorm, 9), (SkillId.MoltenBoulder, 2), (SkillId.Fissure, 1)]));
        Assert.Equal([SkillId.Fissure, SkillId.Firestorm, SkillId.MoltenBoulder], fissure.Skills.Attacks);
        Assert.Equal((CombatKind.Ranged, 15), (fissure.Style.Kind, fissure.Style.CastRange));
        // The provider gives the phase the character plays.
        Assert.Equal([SkillId.Fissure, SkillId.Firestorm, SkillId.MoltenBoulder],
            CharacterProfileProvider.Default.For(Character(12, skills: [(SkillId.Fissure, 1)])).Skills.Attacks);
        // After the respec: Tornado (the last phase the character has points in).
        var tornado = Druid.AsPlayed(Character(38, skills: [(SkillId.Tornado, 15), (SkillId.Hurricane, 9)]));
        Assert.Equal([SkillId.Tornado], tornado.Skills.Attacks);
        Assert.Equal([SkillId.ArcticBlast], tornado.Skills.Reserve); // (for the Ghosts, immune to physical damage: the Hurricane is on them meanwhile)
        Assert.Equal((CombatKind.Ranged, 7), (tornado.Style.Kind, tornado.Style.CastRange));
        // The ranged tactics are theirs in every phase.
        var ranged = new ForCombatKinds(new NoTactic(), CharacterProfileProvider.Default, ForCombatKinds.RangedKinds);
        Assert.True(ranged.AppliesTo(Druid));
        Assert.True(ranged.AppliesTo(fissure));
        Assert.True(ranged.AppliesTo(tornado));
    }

    [Fact]
    public void Every_skill_the_character_casts_is_bound_the_attacks_of_every_phase_cyclone_armor_and_hurricane()
    {
        Assert.Equal(
            [SkillId.TomeOfTownPortal, SkillId.Firestorm, SkillId.MoltenBoulder, SkillId.ArcticBlast, SkillId.Fissure, SkillId.Tornado, SkillId.CycloneArmor, SkillId.Hurricane,
                SkillId.OakSage, SkillId.SummonGrizzly, SkillId.SummonDireWolf, SkillId.SummonSpiritWolf],
            SkillTableAttack.SkillsToBind(Druid, []));
        // The builds before have no fight buff: their bind lists are as they were.
        foreach (var other in Profiles.Builtin.Values.Where(p => p != Druid))
            Assert.Empty(other.FightBuffs);
    }

    [Fact]
    public void The_character_takes_the_act_2_might_mercenary_drinks_mana_and_leaves_what_their_element_does_not_hurt_to_them()
    {
        Assert.True(Druid.UsesMana);
        Assert.Equal([PotionType.Healing, PotionType.Healing, PotionType.Mana, PotionType.Mana], Druid.Belt.Columns());
        foreach (var difficulty in Enum.GetValues<Difficulty>())
            Assert.Equal(MercenaryKind.Act2Offensive, Druid.Mercenary.For(difficulty));
        Assert.Equal(AreaId.LutGholein, Druid.Mercenary.HireIn);
        Assert.Equal(new ImmunityFallback(Mercenary: true), Druid.Immunity);
        Assert.Empty(Druid.Immunity.Skills);
        Assert.Empty(Druid.MobilityManaReserve);
        // Today's gear numbers for a Druid, kept.
        var old = Profiles.Generic(CharacterClass.Druid);
        Assert.Equal((old.LifePerVitality, old.ManaPerEnergy), (Druid.LifePerVitality, Druid.ManaPerEnergy));
        // Molten Boulder's trail of fire is theirs: not stepped out of.
        Assert.Equal(["moltenboulderfirepath"], Druid.OwnGroundFire);
    }

    [GoldenFact]
    public void The_fire_the_character_leaves_on_the_ground_is_made_by_their_molten_boulder()
    {
        var traits = Data.SkillTraits;
        foreach (var missile in Druid.OwnGroundFire)
        {
            Assert.Contains(SkillId.MoltenBoulder, traits.OwnersOf(missile));
            Assert.Contains(Data.Missiles.Values, m => m.Name.Equals(missile, StringComparison.OrdinalIgnoreCase) && m.IsGroundFire);
        }

        // Their attacks' traits, as the attack's tables have them: fire before the respec, Tornado physical (no element).
        Assert.Equal(StatId.FireResist, traits.Find(SkillId.Firestorm)!.Resistance);
        Assert.Equal(StatId.FireResist, traits.Find(SkillId.Fissure)!.Resistance);
        Assert.Null(traits.Find(SkillId.Tornado)!.Resistance);
        Assert.True(traits.Find(SkillId.Fissure)!.Area);
        Assert.True(traits.Find(SkillId.Tornado)!.Pierces);
    }

    // ---- Cyclone Armor and Hurricane ----

    private static StatList Soaking(int left) => new([new Stat(StatId.BoneArmor, left), new Stat(StatId.BoneArmorMax, 20_000)]);

    [Fact]
    public void Cyclone_armor_is_kept_up_from_their_first_point_and_hurricane_is_not_cast_on_the_way()
    {
        Assert.Empty(ProfileBuffs.Due(Druid, Character(20, skills: [(SkillId.Fissure, 9)]), _ => true));
        var windy = Character(38, skills: [(SkillId.CycloneArmor, 14), (SkillId.Hurricane, 9), (SkillId.Tornado, 15)]);
        Assert.Equal([SkillId.CycloneArmor], ProfileBuffs.Due(Druid, windy, _ => true).Select(b => b.Skill));
        Assert.Empty(ProfileBuffs.Due(Druid, windy with { States = [StateId.CycloneArmor], Stats = Soaking(20_000) }, _ => true));
        Assert.Single(ProfileBuffs.Due(Druid, windy with { States = [StateId.CycloneArmor], Stats = Soaking(9_000) }, _ => true)); // (worn thin)
        Assert.Empty(ProfileBuffs.Due(Druid, windy with { Area = AreaId.LutGholein }, _ => true));
    }

    [Fact]
    public void A_wolf_is_put_in_a_boss_s_face_until_the_character_has_the_grizzly()
    {
        Assert.Null(Druid.ShieldOf(Character(44, skills: [(SkillId.OakSage, 1)])));
        Assert.Equal(SkillId.SummonSpiritWolf, Druid.ShieldOf(Character(46, skills: [(SkillId.SummonSpiritWolf, 1)]))!.Skill);
        Assert.Equal(SkillId.SummonDireWolf, Druid.ShieldOf(Character(47, skills: [(SkillId.SummonSpiritWolf, 1), (SkillId.SummonDireWolf, 1)]))!.Skill);
        var bear = Druid.ShieldOf(Character(48, skills: [(SkillId.SummonSpiritWolf, 1), (SkillId.SummonDireWolf, 1), (SkillId.SummonGrizzly, 1)]))!;
        Assert.Equal((SkillId.SummonGrizzly, true), (bear.Skill, bear.Shields));
    }

    [Fact]
    public void Hurricane_is_due_in_a_fight_from_their_first_point_while_it_is_not_round_them()
    {
        var windy = Character(38, skills: [(SkillId.CycloneArmor, 14), (SkillId.Hurricane, 9), (SkillId.Tornado, 15)]);
        Assert.Equal(SkillId.Hurricane, FightBuffs.Due(Druid, windy, _ => true)?.Skill);
        // Up already, without its points, in town, or without its mana or key: none.
        Assert.Null(FightBuffs.Due(Druid, windy with { States = [StateId.Hurricane, StateId.CycloneArmor], Stats = Soaking(9_000) }, _ => true));
        // Cyclone Armor anew once little is left of it, or nothing, its state still on them.
        Assert.Equal(SkillId.CycloneArmor, FightBuffs.Due(Druid, windy with { States = [StateId.Hurricane, StateId.CycloneArmor], Stats = Soaking(6_000) }, _ => true)?.Skill);
        Assert.Equal(SkillId.CycloneArmor, FightBuffs.Due(Druid, windy with { States = [StateId.Hurricane, StateId.CycloneArmor] }, _ => true)?.Skill);
        Assert.Null(FightBuffs.Due(Druid, Character(30, skills: [(SkillId.Fissure, 19)]), _ => true));
        Assert.Null(FightBuffs.Due(Druid, windy with { Area = AreaId.RogueEncampment }, _ => true));
        Assert.Null(FightBuffs.Due(Druid, windy, _ => false));
        // No build before has one.
        Assert.Null(FightBuffs.Due(Profiles.FireSorceress, windy with { Class = CharacterClass.Sorceress }, _ => true));
    }

    [Fact]
    public async Task Hurricane_is_cast_round_them_before_an_attack_once_and_not_again_for_a_moment()
    {
        var keys = new Keys { Bound = [SkillId.Hurricane] };
        var clicks = new Clicks();
        var clock = new FakeClock();
        var buffs = new FightBuffs(AttackRoles.Mana(), new SkillCast(keys, new FakeAim(), new FakeTargeter(), AttackRoles.Keys(), clicks, clock), clock.Time);
        var windy = Character(38, skills: [(SkillId.Hurricane, 9), (SkillId.Tornado, 15)]);
        Assert.True(buffs.Allows(SkillId.Tornado, null));
        Assert.True((await buffs.BeforeAttackAsync(windy)));
        Assert.Equal((1, SkillId.Hurricane), (clicks.StandingStill, keys.Selected[^1]));
        // Its state not shown yet: not cast again at the next attack.
        Assert.False((await buffs.BeforeAttackAsync(windy)));
        Assert.Equal(1, clicks.StandingStill);
        // Round them: nothing to cast.
        clock.Fake.Advance(FightBuffs.RetryAfter);
        Assert.False((await buffs.BeforeAttackAsync(windy with { States = [StateId.Hurricane] })));
        // Worn off, the moment past: cast again.
        Assert.True((await buffs.BeforeAttackAsync(windy)));
        Assert.Equal(2, clicks.StandingStill);
        // Nor while what runs up is to be shot before it is there.
        clock.Fake.Advance(FightBuffs.RetryAfter);
        Assert.False(await new FightBuffs(AttackRoles.Mana(), new SkillCast(keys, new FakeAim(), new FakeTargeter(), AttackRoles.Keys(), clicks, clock), clock.Time) { EachShotCounts = _ => true }
            .BeforeAttackAsync(windy));
        // Not for a Druid before the respec, nor without its key.
        Assert.False((await new FightBuffs(AttackRoles.Mana(), new SkillCast(new Keys(), new FakeAim(), new FakeTargeter(), AttackRoles.Keys(), clicks, clock), clock.Time).BeforeAttackAsync(windy)));
        Assert.False((await buffs.BeforeAttackAsync(Character(20, skills: [(SkillId.Fissure, 9)]))));
        Assert.Equal(2, clicks.StandingStill);
    }

    [GoldenFact]
    public void The_bot_casts_the_fight_buffs_first_before_an_attack()
    {
        var bot = GoldenServices.At(GoldenMoments.All[0]);
        var chain = Assert.IsType<AttackTacticsChain>(Assert.IsType<SkillTableAttack>(bot.Get<IAttackStrategy>()).Tactics);
        Assert.IsType<FightBuffs>(chain.Tactics[0]);
        Assert.Same(bot.Get<FightBuffs>(), chain.Tactics[0]);
    }

    // ---- The respec ----

    [Fact]
    public void The_respec_is_asked_from_38_in_nightmare_only()
    {
        var respec = Druid.Plan!.Respec!;
        Assert.Equal(QuestId.Act1DenOfEvil, respec.Reward);
        Assert.False(respec.Holds(Character(37), Difficulty.Nightmare));
        Assert.True(respec.Holds(Character(38), Difficulty.Nightmare));
        Assert.False(respec.Holds(Character(40), Difficulty.Normal));
        Assert.False(respec.Holds(Character(70), Difficulty.Hell));
        var plan = Druid.Plan!;
        Assert.Same(plan, plan.Current(Difficulty.Nightmare, _ => false));
        Assert.Same(plan.AfterRespec, plan.Current(Difficulty.Nightmare, d => d == Difficulty.Nightmare));
        Assert.Same(plan.AfterRespec, plan.Current(Difficulty.Hell, _ => false));
    }

    // ---- The gear ----

    [GoldenFact]
    public void Their_gear_is_weighed_by_tornado_as_a_caster_and_no_weapon_is_wanted()
    {
        var gear = GearEvaluator.FromProfiles(Data, CharacterProfileProvider.Default);
        var needs = gear.NeedsOf(CharacterClass.Druid);
        Assert.True(needs.Caster);
        Assert.Contains(SkillId.Tornado, needs.Skills.Keys);
        Assert.Empty(gear.WeaponsWanted(Character(12, skills: [(SkillId.Fissure, 1)])));
        Assert.Empty(gear.WeaponsWanted(Character(38, skills: [(SkillId.Tornado, 15)])));
    }

    // ---- The points, spent level by level ----

    /// <summary>
    /// A new Druid's skill points, one a level, the Den of Evil's at 3, Radament's at 15, Izual's two at 21 and Nightmare's
    /// Den of Evil at 33, spent as the plan asks (a point the game refuses, a skill at the most their level allows, waits, as
    /// the panel's click does), then the reset at 38 and the plan after it. Read with the game's skill table.
    /// </summary>
    [GoldenFact]
    public void The_skill_points_go_as_the_guide_levels_them_with_firestorm_and_fissure_then_the_wind()
    {
        var bot = GoldenServices.At(GoldenMoments.All[0]);
        var data = bot.Get<GameDatabase>();
        var before = CharacterBuild.From(Druid.Plan!);
        var after = CharacterBuild.From(Druid.Plan!.AfterRespec!);
        var character = Character(1);
        var unspent = 0;
        var atLevel = new Dictionary<int, IReadOnlyDictionary<SkillId, SkillPoints>>();
        var left = new Dictionary<int, int>();
        for (var level = 2; level <= 40; level++)
        {
            character = character with { Stats = new StatList([new Stat(StatId.Level, level)]) };
            unspent += level switch { 3 or 15 or 33 => 2, 21 => 3, _ => 1 };
            if (level == 38)
            {
                // Akara's reset in Nightmare: every point back (37 levels, the two Dens of Evil, Radament's and Izual's two).
                character = character with { Skills = FrozenDictionary<SkillId, SkillPoints>.Empty };
                unspent = 42;
            }

            var build = level >= 38 ? after : before;
            while (unspent > 0 && bot.Points.NextSkill(build, character) is { } skill)
            {
                var points = character.Skills.TryGetValue(skill, out var p) ? p.Level : 0;
                // (The game takes a skill\'s points one a level from its required one: never a point it would refuse.)
                Assert.True(points < level - data.Skills.Find(skill)!.RequiredLevel + 1, $"At level {level} the spender chose a point the game refuses: {skill} at {points}.");
                character = character with { Skills = character.Skills.Append(new(skill, new SkillPoints((ushort)(points + 1), 0, 0))).GroupBy(s => s.Key).ToFrozenDictionary(g => g.Key, g => g.Last().Value) };
                unspent--;
            }

            atLevel[level] = character.Skills;
            left[level] = unspent;
        }

        int At(int level, SkillId skill) => atLevel[level].ContainsKey(skill) ? atLevel[level][skill].Level : 0;

        // Firestorm from 2 to 5 (the Den of Evil's point with it), Molten Boulder at 6 and 7, Firestorm to 9 at 11.
        Assert.Equal(1, At(2, SkillId.Firestorm));
        Assert.Equal(5, At(5, SkillId.Firestorm));
        Assert.Equal(0, left[5]);
        Assert.Equal(2, At(7, SkillId.MoltenBoulder));
        Assert.Equal(9, At(11, SkillId.Firestorm));
        // One point in Arctic Blast at 12, for what fire does not hurt. Fissure from 13 (as many as their level allows, Radament's
        // point at 15 with them), to 15 at 26; Izual's two at 21, which it cannot take, go on to Firestorm at once.
        Assert.Equal((1, 0), (At(12, SkillId.ArcticBlast), At(12, SkillId.Fissure)));
        Assert.Equal((1, 4), (At(13, SkillId.Fissure), At(15, SkillId.Fissure)));
        Assert.Equal(9, At(20, SkillId.Fissure));
        Assert.Equal(9, At(20, SkillId.Firestorm));
        Assert.Equal(0, left[20]);
        Assert.Equal(15, At(26, SkillId.Fissure));
        Assert.Equal(11, At(26, SkillId.Firestorm));
        Assert.Equal(0, left[26]);
        // Firestorm to 14, Fissure to 19, Firestorm to 19 by 37: every point spent, none in Volcano before the reset.
        Assert.Equal(14, At(29, SkillId.Firestorm));
        Assert.Equal(19, At(33, SkillId.Fissure));
        Assert.Equal(19, At(37, SkillId.Firestorm));
        Assert.Equal((2, 19), (At(37, SkillId.MoltenBoulder), At(37, SkillId.Fissure)));
        Assert.Equal(0, left[37]);

        // After the reset at 38: Tornado and Hurricane at their most for 38 (15 and 9), the Oak Sage and the Grizzly, Arctic Blast and
        // Twister on the way, and the rest into Cyclone Armor: every point spent, none in the fire.
        Assert.Equal((15, 9, 11), (At(38, SkillId.Tornado), At(38, SkillId.Hurricane), At(38, SkillId.CycloneArmor)));
        Assert.Equal((1, 1), (At(38, SkillId.ArcticBlast), At(38, SkillId.Twister)));
        Assert.Equal((1, 1), (At(38, SkillId.OakSage), At(38, SkillId.SummonGrizzly)));
        Assert.Equal(42, atLevel[38].Values.Sum(p => p.Level));
        Assert.Equal(0, left[38]);
        Assert.Equal(0, At(38, SkillId.Firestorm));
        // Then Tornado a point a level.
        Assert.Equal(16, At(39, SkillId.Tornado));
        Assert.Equal(17, At(40, SkillId.Tornado));
        Assert.Equal(0, left[40]);
    }

    [GoldenFact]
    public void Their_stats_go_to_strength_at_12_22_and_26_the_rest_vitality_and_strength_again_after_the_respec()
    {
        var bot = GoldenServices.At(GoldenMoments.All[0]);
        var before = CharacterBuild.From(Druid.Plan!);
        MainPlayer With(int level, int strength) => Character(level) with
        {
            BaseStats = new StatList([new Stat(StatId.Level, level), new Stat(StatId.Strength, strength), new Stat(StatId.Dexterity, 20),
                new Stat(StatId.Vitality, 25), new Stat(StatId.Energy, 20)]),
            Stats = new StatList([new Stat(StatId.Level, level), new Stat(StatId.Strength, strength)]),
        };
        // The plan alone, no outfit waiting for points; Strength past what any worn gear asks where only the plan's own targets are read.
        Assert.Equal(StatId.Vitality, bot.Points.NextStat(before, With(11, 160), default));
        Assert.Equal(StatId.Strength, bot.Points.NextStat(before, With(12, 15), default));
        Assert.Equal(StatId.Strength, bot.Points.NextStat(before, With(22, 30), default));
        Assert.Equal(StatId.Strength, bot.Points.NextStat(before, With(26, 45), default));
        Assert.Equal(StatId.Vitality, bot.Points.NextStat(before, With(30, 160), default));

        var after = CharacterBuild.From(Druid.Plan!.AfterRespec!);
        Assert.Equal(StatId.Strength, bot.Points.NextStat(after, With(38, 30), default));
        Assert.Equal(StatId.Vitality, bot.Points.NextStat(after, With(38, 160), default));
    }

    // ---- Fakes ----

    private sealed class NoTactic : IFightTactic
    {
        public int Order => 0;

        public ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default) => ValueTask.FromResult(Try(context));

        public TacticResult Try(FightContext context) => TacticResult.Pass;
    }

    private sealed class Keys : ISkillCaster
    {
        public List<SkillId> Bound { get; init; } = [];

        public List<SkillId> Selected { get; } = [];

        public int? KeyFor(SkillId skill) => Bound.Contains(skill) ? 0x70 + Bound.IndexOf(skill) : null;

        public Task<RightSkillSelection> SelectRightAsync(MainPlayer player, SkillId skill, SkillSelectTiming timing, string why,
            CancellationToken cancellationToken = default)
        {
            Selected.Add(skill);
            return Task.FromResult(RightSkillSelection.Selected);
        }

        public Task<bool> PressOrCastAsync(MainPlayer player, SkillId skill, int key, Action aim, string why,
            CancellationToken cancellationToken = default) => Task.FromResult(false);
    }

    private sealed class Clicks : IGameInput
    {
        public int StandingStill { get; private set; }

        public void AimAt((int X, int Y) screen)
        {
        }

        public void LeftClick()
        {
        }

        public void RightClick()
        {
        }

        public void ShiftLeftClick()
        {
        }

        public void RightClickStandingStill() => StandingStill++;

        public void PressKey(int virtualKey)
        {
        }

        public void ShiftPressKey(int virtualKey)
        {
        }

        public void TypeText(string text)
        {
        }

        public T Peek<T>((int X, int Y) screen, Func<T> read) => read();
    }
}
