using System.Collections.Frozen;
using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Migration;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.Tests.Session;
using D2Dotnet.Game;
using D2Dotnet.Maps;

namespace D2Dotnet.Automation.Tests.Combat;

/// <summary>
/// Stage 43 of docs/architecture.md: the new roles' decisions. <see cref="Profiles.GenericProfile"/> and the provider's
/// fallback; <see cref="MeleePositioning"/> (reach and reachability), <see cref="HammerPositioning"/> (the spiral's first
/// turn, in the open) and <see cref="RangedPositioning"/>'s place among them; <see cref="TrapPlacement"/> (the spot, the
/// count, the skill); <see cref="ProfileBuffs"/> and <see cref="ProfileSummons"/> (what is due, when);
/// <see cref="ProfileImmunityPolicy"/> (the section's order); <see cref="ForCombatKinds"/> (a ranged build's tactics off
/// for a melee one); <see cref="SkillCast"/> (a cast at herself, a unit, none without a key); the bind list with buffs;
/// and the Fire Sorceress unchanged by all of it until Frozen Armor.
/// </summary>
public sealed class NewRolesTests
{
    private static readonly Point Her = new(100, 100);

    // ---- GenericProfile ----

    [Fact]
    public void The_generic_profile_is_melee_at_reach_3_vitality_after_gear_walking_and_an_act_2_might_mercenary()
    {
        var generic = Profiles.GenericProfile((CharacterClass)99);
        Assert.Equal(CombatKind.Melee, generic.Style.Kind);
        Assert.Equal(3, generic.Style.AttackRange);
        Assert.False(generic.Style.MeleeIsFallback);
        Assert.Empty(generic.Skills.Attacks);
        Assert.NotNull(generic.Plan);
        Assert.Empty(generic.Plan!.Stats);
        Assert.Empty(generic.Plan.StrengthGoal);
        Assert.Equal(StatId.Vitality, generic.Plan.RestOfTheStats);
        Assert.Empty(generic.MobilityManaReserve);
        Assert.False(generic.UsesMana);
        Assert.Equal(MercenaryKind.Act2Offensive, generic.Mercenary.For(Difficulty.Hell));
        Assert.Equal([PotionType.Healing, PotionType.Healing, PotionType.Healing, PotionType.Mana], generic.Belt.Columns());
        Assert.Empty(generic.Buffs);
        Assert.Empty(generic.Summons);
        Assert.Equal(ImmunityFallback.Default, generic.Immunity);
    }

    [Fact]
    public void A_class_the_library_has_no_name_for_plays_the_generic_profile_and_the_eight_keep_theirs()
    {
        var provider = new CharacterProfileProvider();
        Assert.Equal(CombatKind.Melee, provider.For((CharacterClass)99).Style.Kind);
        Assert.Same(Profiles.FireSorceress, provider.For(CharacterClass.Sorceress));
        // (Stage 44: and the Paladin his Hammerdin.)
        Assert.Same(Profiles.Hammerdin, provider.For(CharacterClass.Paladin));
        foreach (var known in Enum.GetValues<CharacterClass>().Where(c => !Profiles.Builtin.ContainsKey(c)))
            Assert.Equal(Profiles.Generic(known).Style, provider.For(known).Style);
    }

    // ---- MeleePositioning ----

    [Fact]
    public void A_swing_reaches_within_the_profile_s_reach_and_not_through_a_wall()
    {
        var melee = new MeleePositioning(new CharacterProfileProvider([Profiles.GenericProfile(CharacterClass.Paladin)]));
        var paladin = Player(CharacterClass.Paladin, Her);
        Assert.Equal(3, melee.ReachOf(paladin));
        Assert.True(melee.HasShot(paladin, Foe(1, new Point(102, 100)), Open()));
        Assert.False(melee.HasShot(paladin, Foe(1, new Point(105, 100)), Open()));
        // A wall at column 101: in reach, but not through it.
        Assert.False(melee.HasShot(paladin, Foe(1, new Point(102, 100)), Walled(101, 102, 90, 110)));
    }

    [Fact]
    public void Out_of_reach_the_spot_is_the_nearest_in_reach_by_the_walk_round_a_wall()
    {
        var melee = new MeleePositioning(new CharacterProfileProvider([Profiles.GenericProfile(CharacterClass.Paladin)]));
        var paladin = Player(CharacterClass.Paladin, Her);
        var target = Foe(1, new Point(110, 100));
        var spot = melee.SpotToAttackFrom(paladin, target, Open());
        Assert.NotNull(spot);
        Assert.True(spot!.Value.DistanceTo(target.Position) <= 3);
        Assert.Equal(Her, melee.SpotToAttackFrom(paladin, Foe(1, new Point(102, 100)), Open()));
        // A wall between with a gap at its south end: the spot is still within reach and on her side of nothing.
        var grid = Walled(105, 106, 0, 104);
        var round = melee.SpotToAttackFrom(paladin, target, grid);
        Assert.NotNull(round);
        Assert.True(MeleePositioning.InReach(round!.Value, target.Position, 3, grid));
        // Walled off entirely: none.
        Assert.Null(melee.SpotToAttackFrom(paladin, target, Walled(105, 106)));
    }

    // ---- HammerPositioning ----

    [Fact]
    public void The_target_is_on_the_spiral_from_1_to_3_and_a_half_with_nothing_between()
    {
        Assert.True(HammerPositioning.OnSpiral(Her, new Point(102, 100), Open()));
        Assert.True(HammerPositioning.OnSpiral(Her, new Point(103, 100), Open()));
        Assert.False(HammerPositioning.OnSpiral(Her, Her, Open()));
        Assert.False(HammerPositioning.OnSpiral(Her, new Point(106, 100), Open()));
        Assert.False(HammerPositioning.OnSpiral(Her, new Point(102, 100), Walled(101, 102, 90, 110, CollisionMap.BlockPlayer | CollisionMap.MissileBarrier)));
    }

    [Fact]
    public void She_stands_in_the_open_for_the_hammers_and_by_a_wall_only_when_there_is_no_open_spot()
    {
        var hammers = new HammerPositioning();
        var paladin = Player(CharacterClass.Paladin, Her);
        var target = Foe(1, new Point(110, 100));
        var spot = hammers.SpotToAttackFrom(paladin, target, Open());
        Assert.NotNull(spot);
        Assert.True(HammerPositioning.OnSpiral(spot!.Value, target.Position, Open()));
        Assert.True(HammerPositioning.IsOpen(spot.Value, Open()));
        // A corridor 3 wide (rows 99 to 101): no open spot, a spot in it all the same.
        var corridor = Corridor(99, 101);
        Assert.False(HammerPositioning.IsOpen(Her, corridor));
        var inCorridor = hammers.SpotToAttackFrom(paladin, target, corridor);
        Assert.NotNull(inCorridor);
        Assert.True(HammerPositioning.OnSpiral(inCorridor!.Value, target.Position, corridor));
        Assert.True(hammers.HasShot(Player(CharacterClass.Paladin, new Point(108, 100)), target, Open()));
    }

    // ---- TrapPlacement ----

    [Fact]
    public void Traps_go_by_the_target_on_the_line_to_her_five_at_most()
    {
        var target = new Point(110, 100);
        Assert.Equal(new Point(107, 100), TrapPlacement.Spot(Her, target, Open()));
        Assert.Equal(target, TrapPlacement.Spot(new Point(108, 100), target, Open()));
        var spot = new Point(107, 100);
        Monster Sentry(uint id, Point at) => Foe(id, at) with { Class = MonsterId.LightningSentry };
        Assert.Equal(5, TrapPlacement.Missing(SkillId.LightningSentry, spot, []));
        Assert.Equal(3, TrapPlacement.Missing(SkillId.LightningSentry, spot, [Sentry(1, spot), Sentry(2, new Point(108, 101)), Sentry(3, new Point(130, 100))]));
        Assert.Equal(0, TrapPlacement.Missing(SkillId.LightningSentry, spot, Enumerable.Range(1, 6).Select(i => Sentry((uint)i, spot))));
        Assert.Equal(0, TrapPlacement.Missing(SkillId.FireBall, spot, []));
        // The first trap of the table she can lay.
        Assert.Equal(SkillId.DeathSentry, TrapPlacement.SkillFrom([SkillId.FireBlast, SkillId.LightningSentry, SkillId.DeathSentry], s => s != SkillId.LightningSentry));
        Assert.Null(TrapPlacement.SkillFrom([SkillId.FireBlast], _ => true));
        // Her traps are never targets.
        Assert.True(Sentry(1, spot).IsPet);
        Assert.False(Sentry(1, spot).IsEnemy);
    }

    // ---- ProfileBuffs ----

    [Fact]
    public void A_buff_is_due_when_its_state_is_missing_from_its_level_out_of_town_with_the_skill_and_the_mana()
    {
        var armored = Profiles.FireSorceress with { Buffs = [new BuffSpec(SkillId.FrozenArmor, StateId.FrozenArmor, From: 5)] };
        var her = Player(CharacterClass.Sorceress, Her, level: 10, skills: [SkillId.FrozenArmor]);
        Assert.Equal([SkillId.FrozenArmor], ProfileBuffs.Due(armored, her, _ => true).Select(b => b.Skill));
        Assert.Empty(ProfileBuffs.Due(armored, her with { States = [StateId.FrozenArmor] }, _ => true));
        Assert.Empty(ProfileBuffs.Due(armored, her with { Area = AreaId.RogueEncampment }, _ => true));
        Assert.Empty(ProfileBuffs.Due(armored, her, _ => false));
        Assert.Empty(ProfileBuffs.Due(armored, Player(CharacterClass.Sorceress, Her, level: 4, skills: [SkillId.FrozenArmor]), _ => true));
        Assert.Empty(ProfileBuffs.Due(armored, Player(CharacterClass.Sorceress, Her, level: 10), _ => true));
    }

    [Fact]
    public void Every_built_in_profile_has_its_buffs_from_the_profile_only()
    {
        // (Stage 43's behaviour commit turns Frozen Armor on for the Fire Sorceress; nothing else casts a buff.)
        // (Stage 44: the Hammerdin's Holy Shield, from 24.)
        foreach (var characterClass in Enum.GetValues<CharacterClass>().Where(c => !Profiles.Builtin.ContainsKey(c)))
            Assert.Empty(CharacterProfileProvider.Default.For(characterClass).Buffs);
        Assert.Equal([new BuffSpec(SkillId.HolyShield, StateId.HolyShield, From: 24)], Profiles.Hammerdin.Buffs);
        Assert.Equal([new BuffSpec(SkillId.FrozenArmor, StateId.FrozenArmor)], Profiles.FireSorceress.Buffs);
        // Bound after her attacks, before Teleport and the tome.
        Assert.Equal([SkillId.FrozenArmor, SkillId.Teleport, SkillId.TomeOfTownPortal], SkillTableAttack.SkillsToBind(CharacterClass.Sorceress, [SkillId.Teleport]).TakeLast(3));
    }

    // ---- ProfileSummons ----

    [Fact]
    public void A_summon_is_due_while_fewer_stand_than_its_count_and_no_enemy_is_near_but_before_a_boss()
    {
        var necro = Profiles.Generic(CharacterClass.Necromancer) with
        {
            Summons = [new SummonSpec(SkillId.ClayGolem) { Units = [MonsterId.ClayGolem] }],
        };
        var her = Player(CharacterClass.Necromancer, Her, level: 10, skills: [SkillId.ClayGolem]);
        var golem = Foe(7, new Point(103, 100)) with { Class = MonsterId.ClayGolem };
        Assert.Equal([(SkillId.ClayGolem, 1)], ProfileSummons.Due(necro, her, [], false, BuffMoment.Lapsed, _ => true).Select(d => (d.Spec.Skill, d.Missing)));
        Assert.Empty(ProfileSummons.Due(necro, her, [golem], false, BuffMoment.Lapsed, _ => true));
        // One left far behind is not counted.
        Assert.Single(ProfileSummons.Due(necro, her, [golem with { Position = new Point(160, 100) }], false, BuffMoment.Lapsed, _ => true));
        Assert.Empty(ProfileSummons.Due(necro, her, [], true, BuffMoment.Lapsed, _ => true));
        Assert.Single(ProfileSummons.Due(necro, her, [], true, BuffMoment.BeforeBoss, _ => true));
        Assert.Empty(ProfileSummons.Due(necro, her with { Area = AreaId.RogueEncampment }, [], false, BuffMoment.Lapsed, _ => true));
        Assert.Empty(ProfileSummons.Due(necro, her, [], false, BuffMoment.Lapsed, _ => false));
        Assert.Empty(ProfileSummons.Due(Profiles.FireSorceress, Player(CharacterClass.Sorceress, Her, level: 10), [], false, BuffMoment.BeforeBoss, _ => true));
    }

    // ---- ProfileImmunityPolicy ----

    [Fact]
    public void An_immune_target_is_left_alone_by_every_built_in_profile_as_before()
    {
        // (Stage 44: but the Hammerdin's, who leaves a magic immune to the mercenary: HammerdinProfileTests. Stage 45: and the
        // Bone Necromancer's, who blows up a corpse beside it: BoneNecroProfileTests. The new builds have their own tests.)
        foreach (var characterClass in Enum.GetValues<CharacterClass>().Where(c => !D2Dotnet.Automation.Tests.Characters.NewBuilds.Has(c)))
        {
            var policy = new ProfileImmunityPolicy();
            Assert.Equal(ImmunityPlan.Skip, policy.Plan(Context(Player(characterClass, Her, level: 30)), Foe(1, new Point(105, 100))));
        }
    }

    [Fact]
    public void The_immunity_s_order_is_a_secondary_skill_a_curse_once_a_fight_the_mercenary_then_skip()
    {
        var amazon = Profiles.Generic(CharacterClass.Amazon) with
        {
            Immunity = new ImmunityFallback(Secondary: SkillId.FireArrow, Curses: [SkillId.LowerResist], Mercenary: true),
        };
        var provider = new CharacterProfileProvider([amazon]);
        var target = Foe(1, new Point(105, 100));
        var her = Player(CharacterClass.Amazon, Her, level: 30, skills: [SkillId.FireArrow, SkillId.LowerResist]);
        Assert.Equal(new ImmunityPlan(ImmunityAction.Cast, SkillId.FireArrow), new ProfileImmunityPolicy(null, provider).Plan(Context(her), target));
        // Out of mana for the arrow: the curse, once a fight; then the mercenary.
        var policy = new ProfileImmunityPolicy((_, s) => s != SkillId.FireArrow, provider);
        var context = Context(her);
        Assert.Equal(new ImmunityPlan(ImmunityAction.Cast, SkillId.LowerResist, IsCurse: true), policy.Plan(context, target));
        context.Session.ImmunityCurses.Add(SkillId.LowerResist);
        Assert.Equal(ImmunityPlan.Mercenary, policy.Plan(context, target));
        // Without the skills and without a mercenary to leave it to: left alone.
        var bare = new CharacterProfileProvider([amazon with { Immunity = amazon.Immunity with { Mercenary = false } }]);
        Assert.Equal(ImmunityPlan.Skip, new ProfileImmunityPolicy(null, bare).Plan(Context(Player(CharacterClass.Amazon, Her, level: 30)), target));
    }

    [Fact]
    public void A_curse_she_has_no_points_in_is_cast_from_the_weapon_swap_once_a_fight()
    {
        // (Stage 47: the Javazon's Wand of Lower Resistance.)
        var target = Foe(1, new Point(105, 100));
        var her = Player(CharacterClass.Amazon, Her, level: 30, skills: [SkillId.LightningFury]);
        var policy = new ProfileImmunityPolicy((_, s) => s == SkillId.LightningFury, null, onSwap: (_, s) => s == SkillId.LowerResist);
        var context = Context(her);
        Assert.Equal(new ImmunityPlan(ImmunityAction.Cast, SkillId.LowerResist, IsCurse: true) { OnSwap = true }, policy.Plan(context, target));
        context.Session.ImmunityCurses.Add(SkillId.LowerResist);
        Assert.Equal(ImmunityPlan.Mercenary, policy.Plan(context, target));
        // No wand on the swap: the mercenary.
        Assert.Equal(ImmunityPlan.Mercenary, new ProfileImmunityPolicy((_, s) => s == SkillId.LightningFury).Plan(Context(her), target));
    }

    // ---- ForCombatKinds ----

    [Fact]
    public async Task A_ranged_build_s_tactics_are_off_for_a_melee_or_stationary_build_and_on_for_the_rest()
    {
        var asked = new List<string>();
        var inner = new Answer(asked);
        var melee = new CharacterProfileProvider([Profiles.GenericProfile(CharacterClass.Paladin)]);
        var gated = new ForCombatKinds(inner, melee, ForCombatKinds.RangedKinds);
        Assert.Equal(inner.Order, gated.Order);
        Assert.Equal(TacticResult.Pass, (await gated.TryAsync(Context(Player(CharacterClass.Paladin, Her)))));
        Assert.Empty(asked);
        Assert.Equal(TacticResult.Handled, (await gated.TryAsync(Context(Player(CharacterClass.Sorceress, Her)))));
        Assert.Equal(["asked"], asked);
        Assert.False(gated.AppliesTo(Profiles.FireSorceress with { Style = Profiles.FireSorceress.Style with { Kind = CombatKind.Stationary } }));
        Assert.True(gated.AppliesTo(Profiles.FireSorceress with { Style = Profiles.FireSorceress.Style with { Kind = CombatKind.Trapper } }));
    }

    // ---- SkillCast ----

    [Fact]
    public async Task A_cast_selects_by_the_key_and_clicks_standing_still_and_without_a_key_casts_nothing()
    {
        var input = new Clicks();
        var keys = new Keys { Bound = [SkillId.FrozenArmor, SkillId.LowerResist] };
        var aim = new Aims();
        var clock = new FakeClock();
        var cast = new SkillCast(keys, aim, input, clock);
        var her = Player(CharacterClass.Sorceress, Her, level: 10);
        Assert.True((await cast.AtSelfAsync(her, SkillId.FrozenArmor, "test")));
        Assert.Equal((1, SkillId.FrozenArmor), (input.StandingStill, keys.Selected[^1]));
        Assert.Equal([(Her, Her)], aim.Aimed);
        Assert.True((await cast.AtUnitAsync(her, Foe(9, new Point(104, 100)), SkillId.LowerResist, "test")));
        Assert.Equal([new UnitId(9)], aim.Held);
        Assert.False((await cast.AtSelfAsync(her, SkillId.BoneArmor, "test")));
        Assert.Equal(2, input.StandingStill);
        // A key that selected something else: the keys bound again, nothing cast.
        keys.Answer = RightSkillSelection.NotSelected;
        Assert.False((await cast.AtSelfAsync(her, SkillId.FrozenArmor, "test")));
        Assert.Equal([SkillId.FrozenArmor], aim.Failed);
    }

    // ---- The bind list, the words ----

    [Fact]
    public void The_bind_list_has_the_buffs_and_summons_after_the_attacks_and_the_sorceress_s_attacks_first()
    {
        var withBuff = Profiles.Generic(CharacterClass.Necromancer) with
        {
            Skills = new SkillTable([SkillId.Teeth]),
            Buffs = [new BuffSpec(SkillId.BoneArmor, StateId.BoneArmor)],
            Summons = [new SummonSpec(SkillId.ClayGolem) { Units = [MonsterId.ClayGolem] }],
        };
        Assert.Equal([SkillId.Teeth, SkillId.BoneArmor, SkillId.ClayGolem, SkillId.TomeOfTownPortal], SkillTableAttack.SkillsToBind(withBuff, []));
        var sorceress = SkillTableAttack.SkillsToBind(CharacterClass.Sorceress, [SkillId.Teleport]);
        Assert.Equal(Profiles.FireSorceress.Skills.Attacks, sorceress.Take(Profiles.FireSorceress.Skills.Attacks.Count));
        Assert.Equal([SkillId.Teleport, SkillId.TomeOfTownPortal], sorceress.TakeLast(2));
    }

    [Fact]
    public void A_skill_is_named_as_a_player_says_it()
    {
        Assert.Equal("Frozen Armor", SkillWords.Of(SkillId.FrozenArmor));
        Assert.Equal("Lightning Sentry", SkillWords.Of(SkillId.LightningSentry));
        Assert.Equal("Teleport", SkillWords.Of(SkillId.Teleport));
        // (Stage 49: as the game writes them.)
        Assert.Equal("Burst of Speed", SkillWords.Of(SkillId.BurstOfSpeed));
        Assert.Equal("Wake of Fire", SkillWords.Of(SkillId.WakeOfFire));
    }

    // ---- Helpers ----

    private static MainPlayer Player(CharacterClass characterClass, Point at, int level = 8, IEnumerable<SkillId>? skills = null) => new()
    {
        Class = characterClass,
        Position = at,
        Area = AreaId.BloodMoor,
        Stats = new StatList([new Stat(StatId.Life, 100), new Stat(StatId.MaxLife, 100), new Stat(StatId.Level, level)]),
        Skills = (skills ?? []).ToFrozenDictionary(s => s, _ => new SkillPoints(1, 0, 0)),
    };

    private static Monster Foe(uint id, Point at) => new()
    {
        Id = new UnitId(id),
        Class = MonsterId.Zombie,
        Position = at,
        Stats = new StatList([new Stat(StatId.Life, 100), new Stat(StatId.MaxLife, 100)]),
    };

    private static FightContext Context(MainPlayer player)
    {
        var target = Foe(1, new Point(105, 100));
        var now = new DateTime(2026, 12, 11, 12, 0, 0, DateTimeKind.Utc);
        return new FightContext(new FightSession(target.Id, target, "Zombie", now, now.AddSeconds(12)), player, target, Open);
    }

    private static MapGrid Open() => Walled(0, 0);

    // A wall from column from to to (exclusive), from row top to bottom (exclusive; all of them by default).
    private static MapGrid Walled(int from, int to, int top = 0, int bottom = 200, ushort flags = CollisionMap.BlockPlayer)
    {
        var cells = new ushort[200 * 200];
        for (var y = top; y < bottom; y++)
            for (var x = from; x < to; x++)
                cells[y * 200 + x] = flags;
        return Grid(cells);
    }

    // Walkable only from row top to bottom (inclusive).
    private static MapGrid Corridor(int top, int bottom)
    {
        var cells = new ushort[200 * 200];
        for (var y = 0; y < 200; y++)
            if (y < top || y > bottom)
                for (var x = 0; x < 200; x++)
                    cells[y * 200 + x] = CollisionMap.BlockPlayer;
        return Grid(cells);
    }

    private static MapGrid Grid(ushort[] cells) =>
        new(new MapLevel { Id = AreaId.BloodMoor, Bounds = new Rect(0, 0, 40, 40), Collision = new CollisionMap(200, 200, cells) });

    private sealed class Answer(List<string> asked) : IFightTactic
    {
        public int Order => 800;

        public ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default) => ValueTask.FromResult(Try(context));

        public TacticResult Try(FightContext context)
        {
            asked.Add("asked");
            return TacticResult.Handled;
        }
    }

    private sealed class Keys : ISkillCaster
    {
        public List<SkillId> Bound { get; init; } = [];

        public List<SkillId> Selected { get; } = [];

        public RightSkillSelection Answer { get; set; } = RightSkillSelection.Selected;

        public int? KeyFor(SkillId skill) => Bound.Contains(skill) ? 0x70 + Bound.IndexOf(skill) : null;

        public Task<RightSkillSelection> SelectRightAsync(MainPlayer player, SkillId skill, SkillSelectTiming timing, string why,
            CancellationToken cancellationToken = default)
        {
            Selected.Add(skill);
            return Task.FromResult(Answer);
        }

        public Task<bool> PressOrCastAsync(MainPlayer player, SkillId skill, int key, Action aim, string why,
            CancellationToken cancellationToken = default) => Task.FromResult(false);
    }

    private sealed class Aims : ILegacyAttack
    {
        public List<(Point Player, Point Target)> Aimed { get; } = [];

        public List<UnitId> Held { get; } = [];

        public List<SkillId> Failed { get; } = [];

        public (int X, int Y) Aim(Point player, Point target, int aimHeight)
        {
            Aimed.Add((player, target));
            return (target.X, target.Y);
        }

        public int AimHeightFor(Monster target) => 55;

        public IDisposable? HoldHover(UnitId target)
        {
            Held.Add(target);
            return null;
        }

        public double ManaCostOf(MainPlayer player, SkillId skill) => 0;

        public Task SkillKeyFailedAsync(SkillId skill, CancellationToken cancellationToken = default)
        {
            SkillKeyFailed(skill);
            return Task.CompletedTask;
        }

        public void SkillKeyFailed(SkillId skill) => Failed.Add(skill);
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
