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
/// Stage 49 of the architecture's migration: <see cref="Profiles.Trapsin"/>, the Assassin's build. Its decisions: Fire Blast thrown
/// from afar, then from their first point in Wake of Fire two of its traps laid by the target with Fire Blast thrown while they
/// burn, then after the respec at 38 in Nightmare five Lightning Sentries and a wait by them; Burst of Speed kept up; the
/// bind list; the belt, mana, mercenary and immunity (a Death Sentry by a corpse, Lower Resist from the swap, the
/// mercenary); the points and stats level by level. The live run is the stage's deferred check.
/// </summary>
public sealed class TrapsinProfileTests
{
    private static CharacterProfile Assassin => Profiles.Trapsin;

    private static GameDatabase Data => GoldenGame.Install!.Data;

    private static MainPlayer Character(int level = 10, AreaId area = AreaId.BloodMoor, params (SkillId Skill, int Points)[] skills) => new()
    {
        Class = CharacterClass.Assassin,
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
    public void The_assassin_plays_the_trap_assassin_proven_live()
    {
        Assert.Same(Assassin, Profiles.Builtin[CharacterClass.Assassin]);
        Assert.Same(Assassin, CharacterProfileProvider.Default.For(CharacterClass.Assassin));
        Assert.Equal(("Trap Assassin", CharacterClass.Assassin), (Assassin.Build, Assassin.Class));
        Assert.False(Assassin.Preview);
        Assert.Empty(Assassin.Auras);
        // A shadow of themselves as a shield, the Master before the Warrior.
        Assert.Equal([SkillId.ShadowMaster, SkillId.ShadowWarrior], Assassin.Summons.Single().AllSkills);
        Assert.True(Assassin.Summons.Single().Shields);
        Assert.Empty(Assassin.FightBuffs);
        Assert.Null(Assassin.CorpseFollowUp);
        Assert.True(NewBuilds.Has(CharacterClass.Assassin));
    }

    [Fact]
    public void The_character_throws_fire_blast_then_lays_two_wake_of_fire_traps_from_12_then_five_sentries_after_the_respec()
    {
        Assert.Equal(CombatKind.Ranged, Assassin.Style.Kind);
        Assert.True(Assassin.Style.MeleeIsFallback);
        Assert.Equal(15, Assassin.Style.CastRange);
        Assert.Equal([SkillId.FireBlast], Assassin.Skills.Attacks);
        // Before Wake of Fire: the base table.
        Assert.Same(Assassin, Assassin.AsPlayed(Character(8, skills: [(SkillId.FireBlast, 5), (SkillId.BurstOfSpeed, 2)])));
        // From its first point: a trapper laying two, Fire Blast beside them.
        var wake = Assassin.AsPlayed(Character(12, skills: [(SkillId.FireBlast, 5), (SkillId.WakeOfFire, 1)]));
        Assert.Equal([SkillId.WakeOfFire, SkillId.FireBlast], wake.Skills.Attacks);
        Assert.Equal((CombatKind.Trapper, 2, 15), (wake.Style.Kind, wake.Style.Traps, wake.Style.CastRange));
        // The provider gives the phase the character plays.
        Assert.Equal([SkillId.WakeOfFire, SkillId.FireBlast],
            CharacterProfileProvider.Default.For(Character(12, skills: [(SkillId.WakeOfFire, 1)])).Skills.Attacks);
        // After the respec: the sentries, five at a spot (the last phase the character has points in).
        var sentries = Assassin.AsPlayed(Character(38, skills: [(SkillId.LightningSentry, 15), (SkillId.ChargedBoltSentry, 9), (SkillId.FireBlast, 1)]));
        Assert.Equal([SkillId.LightningSentry, SkillId.ChargedBoltSentry], sentries.Skills.Attacks);
        // Fire Blast for what is immune to lightning, once it has points enough to kill one.
        Assert.Equal([SkillId.FireBlast], sentries.Skills.InReserve(_ => 8));
        Assert.Empty(sentries.Skills.InReserve(_ => 7));
        Assert.Equal((CombatKind.Trapper, TrapPlacement.MaxTraps), (sentries.Style.Kind, sentries.Style.Traps));
        // The ranged tactics are theirs in every phase (a trapper's too).
        var ranged = new ForCombatKinds(new NoTactic(), CharacterProfileProvider.Default, ForCombatKinds.RangedKinds);
        Assert.True(ranged.AppliesTo(Assassin));
        Assert.True(ranged.AppliesTo(wake));
        Assert.True(ranged.AppliesTo(sentries));
        // Every other build lays the game's five (the default).
        foreach (var other in Profiles.Builtin.Values.Where(p => p != Assassin))
            Assert.Equal(TrapPlacement.MaxTraps, other.Style.Traps);
    }

    [GoldenFact]
    // (Run3824 23:40-23:42, 21 December 2026: sentries laid one after another at a Strangler with five of theirs standing by.)
    public void Five_sentries_with_the_target_in_their_reach_are_enough_wherever_they_were_laid()
    {
        var data = GoldenGame.Install!.Data;
        Assert.Equal(25, TrapPlacement.Reach(data, SkillId.LightningSentry));
        Assert.Equal(25, TrapPlacement.Reach(data, SkillId.ChargedBoltSentry));
        var target = new Point(100, 100);
        Monster Sentry(uint id, int x) => new()
        {
            Id = new UnitId(id), Class = MonsterId.LightningSentry, Position = new Point(x, 100), Stats = new StatList([new Stat(StatId.Life, 100)]),
        };
        // Five at 6 to 20 from it: none missing; two of them 25 and more off: two.
        Assert.Equal(0, TrapPlacement.Missing(SkillId.LightningSentry, target, [Sentry(1, 106), Sentry(2, 107), Sentry(3, 110), Sentry(4, 115), Sentry(5, 120)], 5, 25));
        Assert.Equal(2, TrapPlacement.Missing(SkillId.LightningSentry, target, [Sentry(1, 106), Sentry(2, 107), Sentry(3, 110), Sentry(4, 125), Sentry(5, 130)], 5, 25));
    }

    [Fact]
    public void Their_traps_go_two_or_five_at_a_spot_and_fire_blast_is_thrown_while_they_burn()
    {
        var spot = new Point(107, 100);
        Monster Trap(uint id, MonsterId kind) => new()
        {
            Id = new UnitId(id),
            Class = kind,
            Position = spot,
            Stats = new StatList([new Stat(StatId.Life, 100)]),
        };
        // Two Wake of Fire traps: both missing, then one, then none.
        Assert.Equal(2, TrapPlacement.Missing(SkillId.WakeOfFire, spot, [], 2));
        Assert.Equal(1, TrapPlacement.Missing(SkillId.WakeOfFire, spot, [Trap(1, MonsterId.WakeOfDestruction)], 2));
        Assert.Equal(0, TrapPlacement.Missing(SkillId.WakeOfFire, spot, [Trap(1, MonsterId.WakeOfDestruction), Trap(2, MonsterId.WakeOfDestruction)], 2));
        // Never past the game's cap; the old count is the cap.
        Assert.Equal(TrapPlacement.MaxTraps, TrapPlacement.Missing(SkillId.LightningSentry, spot, [], 9));
        Assert.Equal(TrapPlacement.Missing(SkillId.LightningSentry, spot, [Trap(1, MonsterId.LightningSentry)], TrapPlacement.MaxTraps),
            TrapPlacement.Missing(SkillId.LightningSentry, spot, [Trap(1, MonsterId.LightningSentry)]));
        // Fire Blast beside the traps: thrown while they burn, when the character can; the sentries alone: the character waits.
        Assert.True(TrapPlacement.HasAttackBesides([SkillId.WakeOfFire, SkillId.FireBlast], _ => true));
        Assert.False(TrapPlacement.HasAttackBesides([SkillId.WakeOfFire, SkillId.FireBlast], s => s != SkillId.FireBlast));
        Assert.False(TrapPlacement.HasAttackBesides([SkillId.LightningSentry, SkillId.ChargedBoltSentry], _ => true));
    }

    [Fact]
    public void Every_skill_the_character_casts_is_bound_the_attacks_of_every_phase_burst_of_speed_the_stun_and_the_immunity_s()
    {
        Assert.Equal(
            [SkillId.TomeOfTownPortal, SkillId.FireBlast, SkillId.WakeOfFire, SkillId.LightningSentry, SkillId.ChargedBoltSentry,
                SkillId.BurstOfSpeed, SkillId.Fade, SkillId.ShadowMaster, SkillId.ShadowWarrior, SkillId.MindBlast, SkillId.CloakOfShadows, SkillId.DeathSentry, SkillId.LowerResist, SkillId.PsychicHammer],
            SkillTableAttack.SkillsToBind(Assassin, []));
    }

    [Fact]
    public void The_character_takes_the_act_2_might_mercenary_drinks_mana_and_breaks_an_immunity_by_a_corpse_the_wand_or_them()
    {
        Assert.True(Assassin.UsesMana);
        Assert.Equal([PotionType.Healing, PotionType.Healing, PotionType.Mana, PotionType.Mana], Assassin.Belt.Columns());
        foreach (var difficulty in Enum.GetValues<Difficulty>())
            Assert.Equal(MercenaryKind.Act2Offensive, Assassin.Mercenary.For(difficulty));
        Assert.Equal(AreaId.LutGholein, Assassin.Mercenary.HireIn);
        Assert.Equal((null, SkillId.DeathSentry, true), (Assassin.Immunity.Secondary, Assassin.Immunity.AtCorpse, Assassin.Immunity.Mercenary));
        Assert.Equal([SkillId.DeathSentry, SkillId.LowerResist], Assassin.Immunity.Skills);
        Assert.Empty(Assassin.MobilityManaReserve);
        Assert.Empty(Assassin.OwnGroundFire);
        // Today's gear numbers for an Assassin, kept.
        var old = Profiles.Generic(CharacterClass.Assassin);
        Assert.Equal((old.LifePerVitality, old.ManaPerEnergy), (Assassin.LifePerVitality, Assassin.ManaPerEnergy));
    }

    [Fact]
    public void The_lower_resist_wand_is_wanted_on_their_swap_from_nightmare_and_30()
    {
        Assert.Empty(SwapCurses.Wanted(Assassin, Character(29), Difficulty.Nightmare));
        Assert.Empty(SwapCurses.Wanted(Assassin, Character(40), Difficulty.Normal));
        Assert.Equal([SkillId.LowerResist], SwapCurses.Wanted(Assassin, Character(30), Difficulty.Nightmare));
    }

    [GoldenFact]
    public void Their_skills_are_fire_before_the_respec_and_lightning_after_it()
    {
        var traits = Data.SkillTraits;
        Assert.Equal(StatId.FireResist, traits.Find(SkillId.FireBlast)!.Resistance);
        Assert.Equal(StatId.FireResist, traits.Find(SkillId.WakeOfFire)!.Resistance);
        Assert.Equal(StatId.LightningResist, traits.Find(SkillId.LightningSentry)!.Resistance);
        Assert.Equal(StatId.LightningResist, traits.Find(SkillId.ChargedBoltSentry)!.Resistance);
        // Fire Blast flies to where it is aimed and bursts there (over what is in its way).
        Assert.True(traits.Find(SkillId.FireBlast)!.Area);
        Assert.True(traits.Find(SkillId.FireBlast)!.Pierces);
        // No fire of their own stays burning on the ground (nothing the character would stand in and not step out of).
        var character = new[] { SkillId.FireBlast, SkillId.WakeOfFire };
        Assert.DoesNotContain(Data.Missiles.Values, m => m.IsGroundFire && traits.OwnersOf(m.Name).Overlaps(character));
    }

    // ---- Burst of Speed ----

    [Fact]
    public void Burst_of_speed_is_kept_up_from_their_first_point_out_of_town()
    {
        Assert.Empty(ProfileBuffs.Due(Assassin, Character(5, skills: [(SkillId.FireBlast, 4)]), _ => true));
        var quick = Character(6, skills: [(SkillId.FireBlast, 4), (SkillId.BurstOfSpeed, 1)]);
        Assert.Equal([SkillId.BurstOfSpeed], ProfileBuffs.Due(Assassin, quick, _ => true).Select(b => b.Skill));
        Assert.Empty(ProfileBuffs.Due(Assassin, quick with { States = [StateId.Quickness] }, _ => true));
        Assert.Empty(ProfileBuffs.Due(Assassin, quick with { Area = AreaId.RogueEncampment }, _ => true));
        Assert.Empty(ProfileBuffs.Due(Assassin, quick, _ => false));
    }

    // (The two cannot be active together: Maxroll's Lightning Sentry guide.)
    [Fact]
    public void Fade_takes_burst_of_speed_s_place_and_key_once_learned()
    {
        var learned = Character(54, skills: [(SkillId.LightningSentry, 20), (SkillId.BurstOfSpeed, 3), (SkillId.Fade, 1)]);
        Assert.Equal([SkillId.Fade], ProfileBuffs.Due(Assassin, learned, _ => true).Select(b => b.Skill));
        Assert.Equal(SkillId.Fade, FightBuffs.Due(Assassin, learned, _ => true)?.Skill);
        Assert.Empty(ProfileBuffs.Due(Assassin, learned with { States = [StateId.Fade] }, _ => true));
        // (Behind all others: for a run it borrows Fade's key.)
        Assert.Equal(SkillId.BurstOfSpeed, SkillTableAttack.SkillsToBind(Assassin, [], learned)[^1]);
        Assert.Contains(SkillId.Fade, SkillTableAttack.SkillsToBind(Assassin, [], learned));
    }

    // ---- The respec ----

    [Fact]
    // (From Lightning Sentry's level in Normal: the Grand Vizier of Chaos and their Storm Casters are immune to their fire in every
    // game, and Diablo does not come while they live.)
    public void The_respec_is_asked_from_24_in_normal_only()
    {
        var respec = Assassin.Plan!.Respec!;
        Assert.Equal(QuestId.Act1DenOfEvil, respec.Reward);
        Assert.False(respec.Holds(Character(23), Difficulty.Normal));
        Assert.True(respec.Holds(Character(24), Difficulty.Normal));
        Assert.False(respec.Holds(Character(40), Difficulty.Nightmare));
        Assert.False(respec.Holds(Character(70), Difficulty.Hell));
        var plan = Assassin.Plan!;
        Assert.Same(plan, plan.Current(Difficulty.Normal, _ => false));
        Assert.Same(plan.AfterRespec, plan.Current(Difficulty.Normal, d => d == Difficulty.Normal));
        Assert.Same(plan.AfterRespec, plan.Current(Difficulty.Nightmare, _ => false));
    }

    // ---- The gear ----

    [GoldenFact]
    public void Their_gear_is_weighed_as_a_caster_s_and_no_weapon_is_wanted()
    {
        var gear = GearEvaluator.FromProfiles(Data, CharacterProfileProvider.Default);
        Assert.True(gear.NeedsOf(CharacterClass.Assassin).Caster);
        Assert.Empty(gear.WeaponsWanted(Character(8, skills: [(SkillId.FireBlast, 5)])));
        Assert.Empty(gear.WeaponsWanted(Character(38, skills: [(SkillId.LightningSentry, 15)])));
    }

    // ---- The points, spent level by level ----

    /// <summary>
    /// A new Assassin's skill points, one a level, the Den of Evil's at 3, Radament's at 15, Izual's two at 21 and
    /// Nightmare's Den of Evil at 33, spent as the plan asks (a point the game refuses, a skill at the most their level allows,
    /// waits, as the panel's click does), then the reset at 38 and the plan after it. Read with the game's skill table.
    /// </summary>
    [GoldenFact]
    public void The_skill_points_go_as_the_guide_levels_them_with_fire_blast_and_wake_of_fire_then_the_sentries()
    {
        var bot = GoldenServices.At(GoldenMoments.All[0]);
        var data = bot.Get<GameDatabase>();
        var before = CharacterBuild.From(Assassin.Plan!);
        var after = CharacterBuild.From(Assassin.Plan!.AfterRespec!);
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

        // Fire Blast from 2 to 4 (the Den of Evil's point with it), Claw Mastery at 5, Burst of Speed at 6 and 7, Fire
        // Blast at 8, Burst of Speed from 9 to 11.
        Assert.Equal(1, At(2, SkillId.FireBlast));
        Assert.Equal(4, At(4, SkillId.FireBlast));
        Assert.Equal(1, At(5, SkillId.ClawMastery));
        Assert.Equal(0, left[5]);
        Assert.Equal(2, At(7, SkillId.BurstOfSpeed));
        Assert.Equal(5, At(8, SkillId.FireBlast));
        Assert.Equal(5, At(11, SkillId.BurstOfSpeed));
        // Wake of Fire a point a level from 12 (as many as their level allows), to 20 at 31; the quests' points it cannot take
        // go on to Fire Blast at once (Radament's at 15, Izual's two at 21), none kept waiting: a point kept for Wake of Fire
        // would never be used before it is full (as Kessra spent them live, Fire Blast 6 at 20 and 8 at 21, run3817-3818).
        Assert.Equal(1, At(12, SkillId.WakeOfFire));
        Assert.Equal(9, At(20, SkillId.WakeOfFire));
        Assert.Equal(6, At(20, SkillId.FireBlast));
        Assert.Equal(0, left[20]);
        Assert.Equal(8, At(21, SkillId.FireBlast));
        Assert.Equal(0, left[30]);
        Assert.Equal(20, At(31, SkillId.WakeOfFire));
        Assert.Equal(8, At(31, SkillId.FireBlast));
        Assert.Equal(0, left[31]);
        // Then Fire Blast to 15 by 37: every point spent.
        Assert.Equal(15, At(37, SkillId.FireBlast));
        Assert.Equal((5, 1), (At(37, SkillId.BurstOfSpeed), At(37, SkillId.ClawMastery)));
        Assert.Equal(0, left[37]);

        // After the reset at 38: Lightning Sentry and Death Sentry at their most for 38 (15 and 9), Fire Blast, Shock Web,
        // Claw Mastery and Psychic Hammer on the way, Burst of Speed 3, Cloak of Shadows and Mind Blast 1, and the rest into
        // Charged Bolt Sentry: every point spent, none in Wake of Fire.
        Assert.Equal((15, 9, 9), (At(38, SkillId.LightningSentry), At(38, SkillId.DeathSentry), At(38, SkillId.ChargedBoltSentry)));
        Assert.Equal((3, 1, 1), (At(38, SkillId.BurstOfSpeed), At(38, SkillId.CloakOfShadows), At(38, SkillId.MindBlast)));
        Assert.Equal((1, 1, 1, 1), (At(38, SkillId.FireBlast), At(38, SkillId.ShockWeb), At(38, SkillId.ClawMastery), At(38, SkillId.PsychicHammer)));
        Assert.Equal(42, atLevel[38].Values.Sum(p => p.Level));
        Assert.Equal(0, left[38]);
        Assert.Equal(0, At(38, SkillId.WakeOfFire));
        // Then Charged Bolt Sentry's tenth, and Lightning Sentry a point a level.
        Assert.Equal(10, At(39, SkillId.ChargedBoltSentry));
        Assert.Equal(16, At(40, SkillId.LightningSentry));
        Assert.Equal(0, left[40]);
        // In Hell the guides' order: the sentries, Shock Web, Death Sentry, and Fire Blast last (Maxroll, SegmentNext).
        var hell = Assassin.Plan!.AfterRespec!.Skills.Select(t => t.Skill).ToList();
        // A point each for the shadows (GameRant) between Shock Web and Death Sentry.
        Assert.Equal([SkillId.ShockWeb, SkillId.WeaponBlock, SkillId.ShadowWarrior, SkillId.ShadowMaster, SkillId.DeathSentry, SkillId.FireBlast], hell.TakeLast(6));
    }

    [GoldenFact]
    public void Their_stats_go_to_energy_at_2_and_3_strength_at_11_22_and_26_the_rest_vitality_and_energy_then_strength_after_the_respec()
    {
        var bot = GoldenServices.At(GoldenMoments.All[0]);
        var before = CharacterBuild.From(Assassin.Plan!);
        MainPlayer With(int level, int strength, int energy = 35) => Character(level) with
        {
            BaseStats = new StatList([new Stat(StatId.Level, level), new Stat(StatId.Strength, strength), new Stat(StatId.Dexterity, 20),
                new Stat(StatId.Vitality, 20), new Stat(StatId.Energy, energy)]),
            Stats = new StatList([new Stat(StatId.Level, level), new Stat(StatId.Strength, strength)]),
        };
        // Strength past what any gear asks where only the plan's own targets are read.
        Assert.Equal(StatId.Energy, bot.Points.NextStat(before, With(2, 160, energy: 25), default));
        Assert.Equal(StatId.Vitality, bot.Points.NextStat(before, With(4, 160), default));
        Assert.Equal(StatId.Strength, bot.Points.NextStat(before, With(11, 20), default));
        Assert.Equal(StatId.Strength, bot.Points.NextStat(before, With(22, 30), default));
        Assert.Equal(StatId.Strength, bot.Points.NextStat(before, With(26, 45), default));
        Assert.Equal(StatId.Vitality, bot.Points.NextStat(before, With(30, 160), default));

        // After it: Energy to 35 again first (their sentries' mana), then Strength, then Vitality.
        var after = CharacterBuild.From(Assassin.Plan!.AfterRespec!);
        Assert.Equal(StatId.Energy, bot.Points.NextStat(after, With(24, 30, energy: 25), default));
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
}
