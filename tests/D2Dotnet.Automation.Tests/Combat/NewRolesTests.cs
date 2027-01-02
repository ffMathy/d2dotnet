using System.Collections.Frozen;
using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Automation.Tests.Session;
using D2Dotnet.Game;
using D2Dotnet.Maps;

namespace D2Dotnet.Automation.Tests.Combat;

/// <summary>
/// Stage 43 of the architecture's migration: the new roles' decisions. <see cref="Profiles.GenericProfile"/> and the provider's
/// fallback; <see cref="MeleePositioning"/> (reach and reachability), <see cref="HammerPositioning"/> (the spiral's first
/// turn, in the open) and <see cref="RangedPositioning"/>'s place among them; <see cref="TrapPlacement"/> (the spot, the
/// count, the skill); <see cref="ProfileBuffs"/> and <see cref="ProfileSummons"/> (what is due, when);
/// <see cref="ProfileImmunityPolicy"/> (the section's order); <see cref="ForCombatKinds"/> (a ranged build's tactics off
/// for a melee one); <see cref="SkillCast"/> (a cast at themselves, a unit, none without a key); the bind list with buffs;
/// and the Fire Sorceress unchanged by all of it until Frozen Armor.
/// </summary>
public sealed class NewRolesTests
{
    private static readonly Point Character = new(100, 100);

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
        Assert.Same(Profiles.BlizzardSorceress, provider.For(CharacterClass.Sorceress));
        // (Stage 44: and the Paladin their Hammerdin.)
        Assert.Same(Profiles.Hammerdin, provider.For(CharacterClass.Paladin));
        foreach (var known in Enum.GetValues<CharacterClass>().Where(c => !Profiles.Builtin.ContainsKey(c)))
            Assert.Equal(Profiles.Generic(known).Style, provider.For(known).Style);
    }

    // ---- MeleePositioning ----

    [Fact]
    public void A_swing_reaches_within_the_profile_s_reach_and_not_through_a_wall()
    {
        var melee = new MeleePositioning(new CharacterProfileProvider([Profiles.GenericProfile(CharacterClass.Paladin)]));
        var paladin = Player(CharacterClass.Paladin, Character);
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
        var paladin = Player(CharacterClass.Paladin, Character);
        var target = Foe(1, new Point(110, 100));
        var spot = melee.SpotToAttackFrom(paladin, target, Open());
        Assert.NotNull(spot);
        Assert.True(spot!.Value.DistanceTo(target.Position) <= 3);
        Assert.Equal(Character, melee.SpotToAttackFrom(paladin, Foe(1, new Point(102, 100)), Open()));
        // A wall between with a gap at its south end: the spot is still within reach and on their side of nothing.
        var grid = Walled(105, 106, 0, 104);
        var round = melee.SpotToAttackFrom(paladin, target, grid);
        Assert.NotNull(round);
        Assert.True(MeleePositioning.InReach(round!.Value, target.Position, 3, grid));
        // Walled off entirely: none.
        Assert.Null(melee.SpotToAttackFrom(paladin, target, Walled(105, 106)));
    }

    // ---- HammerPositioning ----

    [Fact]
    public void The_target_is_on_the_spiral_where_a_hammer_passes_it_with_nothing_between()
    {
        // (Duriel 2 west and 2 north of them, and 3 west: hit by every hammer. 1 west and 3 south: by none.)
        Assert.True(HammerPositioning.OnSpiral(Character, new Point(98, 98), Open()));
        Assert.True(HammerPositioning.OnSpiral(Character, new Point(97, 100), Open()));
        Assert.True(HammerPositioning.OnSpiral(Character, new Point(100, 97), Open()));
        Assert.False(HammerPositioning.OnSpiral(Character, new Point(99, 103), Open()));
        Assert.False(HammerPositioning.OnSpiral(Character, new Point(102, 100), Open()));
        Assert.True(HammerPositioning.IsNear(Character, new Point(102, 100), Open()));
        Assert.False(HammerPositioning.OnSpiral(Character, Character, Open()));
        Assert.False(HammerPositioning.OnSpiral(Character, new Point(106, 100), Open()));
        Assert.False(HammerPositioning.OnSpiral(Character, new Point(98, 98), Walled(99, 100, 90, 110, CollisionMap.BlockPlayer | CollisionMap.MissileBarrier)));
    }

    // (A hut at their back: 32 hammers at three Zakarumites and not one hurt, run3962 23:08:37.)
    [Fact]
    public void A_hammer_that_ends_at_the_wall_or_passes_by_the_one_beside_them_is_no_attack_on_it()
    {
        var wall = Walled(99, 100, 90, 110, CollisionMap.BlockPlayer | CollisionMap.MissileBarrier);
        Assert.True(HammerPositioning.MissOneBeside(Character, new Point(102, 100), wall));
        // (3 south: 13 hammers past a Corpulent, run3963 23:28:34; 1 east and 2 north: 20 past an Abyss Knight, 23:36:34.)
        Assert.True(HammerPositioning.MissOneBeside(Character, new Point(100, 103), Open()));
        Assert.True(HammerPositioning.MissOneBeside(Character, new Point(101, 98), Open()));
        // On its way before any wall, or not beside them at all: the hammer's.
        Assert.False(HammerPositioning.MissOneBeside(Character, new Point(98, 98), Open()));
        Assert.False(HammerPositioning.MissOneBeside(Character, new Point(110, 100), wall));
    }

    // (A Sand Warrior one east and two south in a tunnel, stepped round for 22 s and no hammer thrown: run4637 01:00:10, 2 January 2027. An Abyss Knight so far off is missed.)
    [GoldenFact]
    public void A_hammer_hits_a_wide_body_by_its_corner_and_an_egg_only_in_its_middle()
    {
        var beside = new Point(Character.X + 1, Character.Y + 2);
        Assert.Equal((1, 2, 3), (Width(MonsterId.SandMaggotEgg), Width(MonsterId.AbyssKnight), Width(MonsterId.SandWarrior)));
        Assert.True(HammerPositioning.Passes(Character, beside, Open(), 1.5));
        Assert.False(HammerPositioning.Passes(Character, beside, Open()));
        Assert.True(new HammerPositioning { Within = _ => 1.5 }.HasShot(new MainPlayer { Position = Character }, new Monster { Position = beside }, Open()));

        // No spot where its body is: the nearest a hammer passes it from that the character can stand at.
        var warrior = new Monster { Position = new Point(Character.X + 4, Character.Y) };
        var spot = new HammerPositioning { Within = _ => 1.5, Room = _ => 2.2 }.SpotToAttackFrom(new MainPlayer { Position = Character }, warrior, Open())!.Value;
        Assert.True(spot.DistanceTo(warrior.Position) >= 2.2 && HammerPositioning.Passes(spot, warrior.Position, Open(), 1.5), $"{spot.X - warrior.Position.X},{spot.Y - warrior.Position.Y}");

        static int Width(MonsterId kind) => GoldenGame.Install!.Data.Monsters.Find(kind)!.Width;
    }

    // (Pinned by twelve, the sword at one the hammers missed, the others unhurt: run3964 23:56:18.)
    [Fact]
    public void Hammers_pass_whoever_stands_on_their_way_whoever_they_are_cast_at()
    {
        Assert.True(HammerPositioning.Passes(Character, new Point(98, 98), Open()));
        Assert.True(HammerPositioning.Passes(Character, new Point(103, 97), Open()));
        Assert.False(HammerPositioning.Passes(Character, new Point(100, 103), Open()));
        Assert.All(HammerPositioning.FirstTurn, step => Assert.True(new Point(0, 0).DistanceTo(step) <= HammerPositioning.HitRange));
    }

    // (The way of the game's own hammers, measured in the Spider Forest, and followed to the end in the Throne of Destruction: 4.7 s, 13 off; 2 January 2027.)
    [Fact]
    public void A_hammer_flies_two_and_a_half_turns_each_wider_than_the_last()
    {
        Assert.Equal(HammerPositioning.FirstTurn, HammerPositioning.Flight.Take(HammerPositioning.FirstTurn.Length).Select(f => f.Step));
        Assert.InRange(HammerPositioning.Flight[^1].Seconds, 4.5, 4.8);
        Assert.Equal(13, HammerPositioning.Flight[^1].Step.DistanceTo(new Point(0, 0)), 0.5);
        Assert.InRange(HammerPositioning.Flight.First(f => f.Step == new Point(-7, 0)).Seconds, 1.75, 1.95);
    }

    // Three that stand south, one of them on the hammers' way from here: a step or two north west and all three are, early on.
    [Fact]
    public void The_place_for_the_hammers_is_where_they_come_to_most_of_a_pack_soonest()
    {
        var hammers = new HammerPositioning { Room = _ => 2 };
        Monster[] pack = [Foe(1, new Point(101, 103)), Foe(2, new Point(100, 104)), Foe(3, new Point(102, 104))];
        var place = hammers.BetterPlace(Character, Open(), pack, _ => false)!;
        Assert.Equal(Character, place.Way[0]);
        Assert.Equal((1, 3), (place.HitHere, place.Hit));
        Assert.True(place.Worth > place.WorthHere + 0.5);
        Assert.All(place.Way.Skip(1), p => Assert.All(pack, m => Assert.True(m.Position.DistanceTo(p) >= 2)));
        // (A step may end a subtile beside its spot: still better there than where the character stood.)
        Assert.All([new Point(1, 0), new Point(-1, 0), new Point(0, 1), new Point(0, -1)], (Point off) =>
            Assert.True(hammers.WorthOf(new Point(place.Way[^1].X + off.X, place.Way[^1].Y + off.Y), Open(), pack).Worth > place.WorthHere));
        // From there no other is clearly better; nor is one looked for where the hammers come to all at once already.
        Assert.Null(hammers.BetterPlace(place.Way[^1], Open(), pack, _ => false));
        Assert.Null(hammers.BetterPlace(Character, Open(), [Foe(1, new Point(98, 100)), Foe(2, new Point(98, 98))], _ => false));
        Assert.Null(hammers.BetterPlace(Character, Open(), pack, _ => true));
    }

    [Theory]
    [InlineData(1, false)] // standing there, beyond the flight
    [InlineData(2, true)] // walking up: hit where it gets to, on the west side
    public void One_that_walks_up_counts_where_it_gets_to(int mode, bool hit)
    {
        var (count, worth) = new HammerPositioning { Room = _ => 1 }.WorthOf(Character, Open(), [Foe(1, new Point(80, 100)) with { Mode = (uint)mode }]);
        Assert.Equal((hit ? 1 : 0, hit), (count, worth > 0));
    }

    [Fact]
    public void One_nearly_dead_counts_for_two_where_the_hammers_are_thrown_from()
    {
        var whole = Foe(1, new Point(100, 96));
        double Worth(int life) => new HammerPositioning().WorthOf(Character, Open(), [whole with { Stats = new StatList([new Stat(StatId.Life, (Monster.FullLife * life + 99) / 100)]) }]).Worth;
        Assert.True(Worth(100) > 0);
        Assert.Equal(2 * Worth(100), Worth(20));
        Assert.Equal(Worth(100), Worth(60));
    }

    [Fact]
    public void A_wall_ends_the_hammers_for_those_further_along_their_way()
    {
        Monster[] pack = [Foe(1, new Point(100, 96)), Foe(2, new Point(93, 100))];
        Assert.Equal(2, new HammerPositioning().WorthOf(Character, Open(), pack).Hit);
        Assert.Equal(0, new HammerPositioning().WorthOf(Character, Walled(99, 100, 90, 110, CollisionMap.BlockPlayer | CollisionMap.MissileBarrier), pack).Hit);
    }

    [Fact]
    public void A_spot_for_the_hammers_whose_way_was_blocked_is_left_out_for_another()
    {
        var hammers = new HammerPositioning();
        var paladin = Player(CharacterClass.Paladin, Character);
        var target = Foe(1, new Point(101, 98));
        var first = Assert.NotNull(hammers.SpotToAttackFrom(paladin, target, Open()));
        var other = Assert.NotNull(hammers.SpotToAttackFrom(paladin, target, Open(), [first]));
        Assert.True(HammerPositioning.OnSpiral(first, target.Position, Open()));
        Assert.True(HammerPositioning.OnSpiral(other, target.Position, Open()));
        Assert.True(other.DistanceTo(first) >= 2);
    }

    [Fact]
    public void The_character_stands_in_the_open_for_the_hammers_and_by_a_wall_only_when_there_is_no_open_spot()
    {
        var hammers = new HammerPositioning();
        var paladin = Player(CharacterClass.Paladin, Character);
        var target = Foe(1, new Point(110, 100));
        var spot = hammers.SpotToAttackFrom(paladin, target, Open());
        Assert.NotNull(spot);
        Assert.True(HammerPositioning.OnSpiral(spot!.Value, target.Position, Open()));
        Assert.True(HammerPositioning.IsOpen(spot.Value, Open()));
        // A corridor 3 wide (rows 99 to 101): no open spot, a spot in it all the same.
        var corridor = Corridor(99, 101);
        Assert.False(HammerPositioning.IsOpen(Character, corridor));
        var inCorridor = hammers.SpotToAttackFrom(paladin, target, corridor);
        Assert.NotNull(inCorridor);
        Assert.True(HammerPositioning.OnSpiral(inCorridor!.Value, target.Position, corridor));
        Assert.True(hammers.HasShot(Player(CharacterClass.Paladin, new Point(112, 100)), target, Open()));
        Assert.False(hammers.HasShot(Player(CharacterClass.Paladin, new Point(108, 100)), target, Open()));
    }

    // ---- TrapPlacement ----

    [Fact]
    public void Traps_go_by_the_target_on_the_line_to_their_five_at_most()
    {
        var target = new Point(110, 100);
        Assert.Equal(new Point(107, 100), TrapPlacement.Spot(Character, target, Open()));
        Assert.Equal(target, TrapPlacement.Spot(new Point(108, 100), target, Open()));
        // One further off than the character throws: as far towards it as they do, while the traps see it from there.
        Assert.Equal(new Point(107, 100), TrapPlacement.Spot(Character, target, Open(), 15, 25));
        Assert.Equal(new Point(115, 100), TrapPlacement.Spot(Character, new Point(130, 100), Open(), 15, 25));
        Assert.Null(TrapPlacement.Spot(Character, new Point(138, 100), Open(), 15, 25));
        // A wall between them: beside its end, seen from both; none when it goes on.
        var behind = new Point(115, 100);
        var ends = Walled(110, 112, bottom: 105, flags: CollisionMap.MissileFlight);
        var beside = Assert.NotNull(TrapPlacement.Spot(Character, behind, ends, 15, 25));
        Assert.True(ends.IsLineClear(Character, beside) && ends.IsLineClear(beside, behind));
        // Nor by the end so close that a trap landing a step off sees nothing (run4418 10:14:53, 29 December 2026).
        Point[] landings = [new(beside.X + 1, beside.Y), new(beside.X - 1, beside.Y), new(beside.X, beside.Y + 1), new(beside.X, beside.Y - 1)];
        Assert.All(landings.Where(ends.IsWalkable), at => Assert.True(ends.IsLineClear(at, behind)));
        Assert.Null(TrapPlacement.Spot(Character, behind, Walled(110, 112, flags: CollisionMap.MissileFlight), 15, 25));
        // Bars, which a missile flies through as over lava: by the target, and on this side of them once a round there brought no trap (run4444 17:00:38, 29 December 2026).
        var cells = new ushort[200 * 200];
        for (var y = 0; y < 200; y++)
            cells[y * 200 + 110] = CollisionMap.BlockPlayer;
        var bars = Grid(new ushort[200 * 200]);
        bars.Overlay(new Rect(0, 0, 200, 200), cells); // (as the running game has it: a generated map's are taken for a wall)
        var by = Assert.NotNull(TrapPlacement.Spot(Character, behind, bars, 15, 25));
        Assert.Equal(new Point(112, 100), by);
        Assert.True(TrapPlacement.NothingLanded(Character, by, bars, []));
        Assert.False(TrapPlacement.NothingLanded(Character, by, bars, [Foe(9, by) with { Class = MonsterId.LightningSentry }]));
        Assert.False(TrapPlacement.NothingLanded(Character, new Point(107, 100), bars, []));
        var before = Assert.NotNull(TrapPlacement.Spot(Character, behind, bars, 15, 25, barred: true));
        Assert.True(before.X < 110 && bars.IsLineClear(before, behind));
        var spot = new Point(107, 100);
        Monster Sentry(uint id, Point at) => Foe(id, at) with { Class = MonsterId.LightningSentry };
        Assert.Equal(5, TrapPlacement.Missing(SkillId.LightningSentry, spot, []));
        Assert.Equal(3, TrapPlacement.Missing(SkillId.LightningSentry, spot, [Sentry(1, spot), Sentry(2, new Point(108, 101)), Sentry(3, new Point(130, 100))]));
        Assert.Equal(0, TrapPlacement.Missing(SkillId.LightningSentry, spot, Enumerable.Range(1, 6).Select(i => Sentry((uint)i, spot))));
        Assert.Equal(0, TrapPlacement.Missing(SkillId.FireBall, spot, []));
        // One behind a wall shoots at nothing here (run4096 14:30:32, 25 December 2026).
        var walled = Walled(120, 122, flags: 0xFFFF);
        Assert.Equal([1u], TrapPlacement.Seeing([Sentry(1, spot), Sentry(2, new Point(125, 100))], target, walled).Select(t => t.Id.Value));
        Assert.Equal(2, TrapPlacement.Seeing([Sentry(1, spot), Sentry(2, new Point(125, 100))], target, null).Count);
        // Where the target is nearest it, not a Sand Warrior no lightning hurts (run4431 13:32:13, 29 December 2026).
        Assert.Equal(spot, TrapPlacement.AwayFromUnhurt(spot, Character, target, Open(), 15, [new Point(120, 100)]));
        Point[] warriors = [new(106, 100), new(108, 102)];
        var away = Assert.NotNull(TrapPlacement.AwayFromUnhurt(spot, Character, target, Open(), 15, warriors));
        Assert.All(warriors, w => Assert.True(w.DistanceTo(away) > target.DistanceTo(away)));
        Assert.Null(TrapPlacement.AwayFromUnhurt(spot, Character, target, Open(), 15, [target])); // (on top of it: no such spot)
        Assert.Equal(1, TrapPlacement.Wasted([Sentry(1, spot), Sentry(2, away)], target, warriors));
        // The first trap of the table the character can lay.
        Assert.Equal(SkillId.DeathSentry, TrapPlacement.SkillFrom([SkillId.FireBlast, SkillId.LightningSentry, SkillId.DeathSentry], s => s != SkillId.LightningSentry));
        Assert.Null(TrapPlacement.SkillFrom([SkillId.FireBlast], _ => true));
        // Their traps are never targets.
        Assert.True(Sentry(1, spot).IsPet);
        Assert.False(Sentry(1, spot).IsEnemy);
    }

    // ---- ProfileBuffs ----

    [Fact]
    public void A_buff_is_due_when_its_state_is_missing_from_its_level_out_of_town_with_the_skill_and_the_mana()
    {
        var armored = Profiles.FireSorceress with { Buffs = [new BuffSpec(SkillId.FrozenArmor, StateId.FrozenArmor, From: 5)] };
        var character = Player(CharacterClass.Sorceress, Character, level: 10, skills: [SkillId.FrozenArmor]);
        Assert.Equal([SkillId.FrozenArmor], ProfileBuffs.Due(armored, character, _ => true).Select(b => b.Skill));
        Assert.Empty(ProfileBuffs.Due(armored, character with { States = [StateId.FrozenArmor] }, _ => true));
        Assert.Empty(ProfileBuffs.Due(armored, character with { Area = AreaId.RogueEncampment }, _ => true));
        Assert.Empty(ProfileBuffs.Due(armored, character, _ => false));
        Assert.Empty(ProfileBuffs.Due(armored, Player(CharacterClass.Sorceress, Character, level: 4, skills: [SkillId.FrozenArmor]), _ => true));
        Assert.Empty(ProfileBuffs.Due(armored, Player(CharacterClass.Sorceress, Character, level: 10), _ => true));
    }

    // (Brakka's Battle Orders, 12 with 8 spent, a point in Shout and 2 in Battle Command: 1152 life down to 686 as it ran out 156 s after its cast,
    // run4145 04:36:19 to 04:38:55, 26 December 2026.)
    [GoldenFact]
    public void Battle_Orders_lasts_as_long_as_the_table_says()
    {
        var points = new Dictionary<SkillId, int> { [SkillId.Shout] = 1, [SkillId.BattleCommand] = 2, [SkillId.BattleOrders] = 8 };
        var lengths = GoldenGame.Install!.Data.SkillLengths;
        Assert.Equal(155, lengths.Of(SkillId.BattleOrders, 12, s => points.GetValueOrDefault(s))!.Value.TotalSeconds);
        Assert.Null(lengths.Of(SkillId.WarCry, 0, _ => 0));
        Assert.NotNull(lengths.Of(SkillId.HolyShield, 4, _ => 0));
        Assert.NotNull(lengths.Of(SkillId.BurstOfSpeed, 5, _ => 0));
    }

    [Theory]
    [InlineData(BuffMoment.LeavingTown, 168, 84)]
    [InlineData(BuffMoment.BeforeBoss, 168, 84)]
    [InlineData(BuffMoment.Lapsed, 168, 15)]
    [InlineData(BuffMoment.Lapsed, 40, 10)]
    public void A_buff_is_renewed_sooner_in_town_and_before_a_boss_than_on_the_way(BuffMoment moment, int lasts, int within) =>
        Assert.Equal(TimeSpan.FromSeconds(within), ProfileBuffs.RenewedWithin(TimeSpan.FromSeconds(lasts), moment));

    [Fact]
    public void A_buff_about_to_run_out_is_due_again_while_it_is_still_on_them()
    {
        var armored = Profiles.FireSorceress with { Buffs = [new BuffSpec(SkillId.FrozenArmor, StateId.FrozenArmor)] };
        var character = Player(CharacterClass.Sorceress, Character, level: 10, skills: [SkillId.FrozenArmor]) with { States = [StateId.FrozenArmor] };
        Assert.Empty(ProfileBuffs.Due(armored, character, _ => true, _ => false));
        Assert.Equal([SkillId.FrozenArmor], ProfileBuffs.Due(armored, character, _ => true, _ => true).Select(b => b.Skill));
    }

    // (A Druid came out of their portal among three Blood Lords without their Oak Sage and Cyclone Armor, which the game lets be cast in town; run4408 06:18:26, 29 December 2026.)
    [Theory]
    [InlineData(SkillId.FrozenArmor, true)]
    [InlineData(SkillId.BattleOrders, false)]
    public void Before_leaving_town_what_the_game_lets_be_cast_there_is_put_on(SkillId allowed, bool puts)
    {
        var armored = Profiles.Generic(CharacterClass.Sorceress) with { Buffs = [new BuffSpec(SkillId.FrozenArmor, StateId.FrozenArmor)] };
        var character = Player(CharacterClass.Sorceress, Character, level: 10, skills: [SkillId.FrozenArmor]) with { Area = AreaId.RogueEncampment };
        Assert.Empty(ProfileBuffs.Due(armored, character, _ => true, _ => false));
        Assert.Equal(puts ? [SkillId.FrozenArmor] : [], ProfileBuffs.Due(armored, character, _ => true, _ => false, s => s == allowed).Select(b => b.Skill));
    }

    [Theory]
    [InlineData(CharacterClass.Barbarian, SkillId.BattleOrders, StateId.BattleOrders)]
    [InlineData(CharacterClass.Paladin, SkillId.HolyShield, StateId.HolyShield)]
    public void A_buff_a_fight_is_not_fought_without_is_cast_again_in_it(CharacterClass @class, SkillId skill, StateId state)
    {
        var character = Player(@class, Character, level: 40, skills: [skill]);
        var profile = @class == CharacterClass.Barbarian ? Profiles.WarCryBarb : Profiles.Hammerdin;
        Assert.Equal(skill, FightBuffs.Due(profile, character, _ => true)?.Skill);
        Assert.Null(FightBuffs.Due(profile, character with { States = [state] }, _ => true));
    }

    [Fact]
    public void Every_built_in_profile_has_its_buffs_from_the_profile_only()
    {
        // (Stage 43's behaviour commit turns Frozen Armor on for the Fire Sorceress; nothing else casts a buff.)
        // (Stage 44: the Hammerdin's Holy Shield, from 24.)
        foreach (var characterClass in Enum.GetValues<CharacterClass>().Where(c => !Profiles.Builtin.ContainsKey(c)))
            Assert.Empty(CharacterProfileProvider.Default.For(characterClass).Buffs);
        Assert.Equal([new BuffSpec(SkillId.HolyShield, StateId.HolyShield, From: 24) { InFight = true }], Profiles.Hammerdin.Buffs);
        Assert.Equal([new BuffSpec(SkillId.FrozenArmor, StateId.FrozenArmor)], Profiles.FireSorceress.Buffs);
        // Bound after their attacks (and their wand's Lower Resist, since 2026-12-16, after it); Teleport and the tome first of all
        // since 17 December 2026.
        Assert.Equal([SkillId.FrozenArmor, SkillId.LowerResist, SkillId.StaticField], SkillTableAttack.SkillsToBind(CharacterClass.Sorceress, [SkillId.Teleport]).TakeLast(3));
    }

    // ---- ProfileSummons ----

    [Fact]
    public void A_summon_is_due_while_fewer_stand_than_its_count_and_no_enemy_is_near_but_before_a_boss()
    {
        var necro = Profiles.Generic(CharacterClass.Necromancer) with
        {
            Summons = [new SummonSpec(SkillId.ClayGolem) { Units = [MonsterId.ClayGolem] }],
        };
        var character = Player(CharacterClass.Necromancer, Character, level: 10, skills: [SkillId.ClayGolem]);
        var golem = Foe(7, new Point(103, 100)) with { Class = MonsterId.ClayGolem };
        Assert.Equal([(SkillId.ClayGolem, 1)], ProfileSummons.Due(necro, character, [], false, BuffMoment.Lapsed, _ => true).Select(d => (d.Spec.Skill, d.Missing)));
        Assert.Empty(ProfileSummons.Due(necro, character, [golem], false, BuffMoment.Lapsed, _ => true));
        // One left far behind is not counted.
        Assert.Single(ProfileSummons.Due(necro, character, [golem with { Position = new Point(160, 100) }], false, BuffMoment.Lapsed, _ => true));
        Assert.Empty(ProfileSummons.Due(necro, character, [], true, BuffMoment.Lapsed, _ => true));
        Assert.Single(ProfileSummons.Due(necro, character, [], true, BuffMoment.BeforeBoss, _ => true));
        Assert.Empty(ProfileSummons.Due(necro, character with { Area = AreaId.RogueEncampment }, [], false, BuffMoment.Lapsed, _ => true));
        Assert.Single(ProfileSummons.Due(necro, character with { Area = AreaId.RogueEncampment }, [], false, BuffMoment.LeavingTown, _ => true));
        Assert.Empty(ProfileSummons.Due(necro, character, [], false, BuffMoment.Lapsed, _ => false));
        Assert.Empty(ProfileSummons.Due(Profiles.FireSorceress, Player(CharacterClass.Sorceress, Character, level: 10), [], false, BuffMoment.BeforeBoss, _ => true));
    }

    // ---- ProfileImmunityPolicy ----

    [Fact]
    public void An_immune_target_is_the_sorceress_s_mercenary_s_and_left_alone_by_the_profiles_without_a_plan()
    {
        // (Stage 44: but the Hammerdin's, who leaves a magic immune to the mercenary: HammerdinProfileTests. Stage 45: and the
        // Bone Necromancer's, who blows up a corpse beside it: BoneNecroProfileTests. The new builds have their own tests.)
        foreach (var characterClass in Enum.GetValues<CharacterClass>().Where(c => !D2Dotnet.Automation.Tests.Characters.NewBuilds.Has(c)))
        {
            var policy = new ProfileImmunityPolicy();
            // (The Sorceress's since 2026-12-14: the Grand Vizier of Chaos is immune to fire in every game of Nightmare. Them
            // Lower Resist since 2026-12-16 is a wand's on the swap, which this policy is not told of: the mercenary.)
            Assert.Equal(characterClass == CharacterClass.Sorceress ? ImmunityPlan.Mercenary : ImmunityPlan.Skip, policy.Plan(Context(Player(characterClass, Character, level: 30)), Foe(1, new Point(105, 100))));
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
        var character = Player(CharacterClass.Amazon, Character, level: 30, skills: [SkillId.FireArrow, SkillId.LowerResist]);
        Assert.Equal(new ImmunityPlan(ImmunityAction.Cast, SkillId.FireArrow), new ProfileImmunityPolicy(null, provider).Plan(Context(character), target));
        // Out of mana for the arrow: the curse, once a fight; then the mercenary.
        var policy = new ProfileImmunityPolicy((_, s) => s != SkillId.FireArrow, provider);
        var context = Context(character);
        Assert.Equal(new ImmunityPlan(ImmunityAction.Cast, SkillId.LowerResist, IsCurse: true), policy.Plan(context, target));
        context.Session.ImmunityCurses.Add(SkillId.LowerResist);
        Assert.Equal(ImmunityPlan.Mercenary, policy.Plan(context, target));
        // Without the skills and without a mercenary to leave it to: left alone.
        var bare = new CharacterProfileProvider([amazon with { Immunity = amazon.Immunity with { Mercenary = false } }]);
        Assert.Equal(ImmunityPlan.Skip, new ProfileImmunityPolicy(null, bare).Plan(Context(Player(CharacterClass.Amazon, Character, level: 30)), target));
    }

    [Fact]
    public void A_curse_the_character_has_no_points_in_is_cast_from_the_weapon_swap_once_a_fight()
    {
        // (Stage 47: the Javazon's Wand of Lower Resistance.)
        var target = Foe(1, new Point(105, 100));
        var character = Player(CharacterClass.Amazon, Character, level: 30, skills: [SkillId.LightningFury]);
        var policy = new ProfileImmunityPolicy((_, s) => s == SkillId.LightningFury, null, onSwap: (_, s) => s == SkillId.LowerResist);
        var context = Context(character);
        Assert.Equal(new ImmunityPlan(ImmunityAction.Cast, SkillId.LowerResist, IsCurse: true) { OnSwap = true }, policy.Plan(context, target));
        context.Session.ImmunityCurses.Add(SkillId.LowerResist);
        Assert.Equal(ImmunityPlan.Mercenary, policy.Plan(context, target));
        // No wand on the swap: the mercenary.
        Assert.Equal(ImmunityPlan.Mercenary, new ProfileImmunityPolicy((_, s) => s == SkillId.LightningFury).Plan(Context(character), target));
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
        Assert.Equal(TacticResult.Pass, (await gated.TryAsync(Context(Player(CharacterClass.Paladin, Character)))));
        Assert.Empty(asked);
        Assert.Equal(TacticResult.Handled, (await gated.TryAsync(Context(Player(CharacterClass.Sorceress, Character)))));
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
        var aim = new FakeAim();
        var held = new FakeTargeter();
        var failures = new KeyFailures();
        var clock = new FakeClock();
        var cast = new SkillCast(keys, aim, held, AttackRoles.Keys(failures), input, clock);
        var character = Player(CharacterClass.Sorceress, Character, level: 10);
        Assert.True((await cast.AtSelfAsync(character, SkillId.FrozenArmor, "test")));
        Assert.Equal((1, SkillId.FrozenArmor), (input.StandingStill, keys.Selected[^1]));
        Assert.Equal([(Character, Character)], aim.Aimed);
        Assert.True((await cast.AtUnitAsync(character, Foe(9, new Point(104, 100)), SkillId.LowerResist, "test")));
        Assert.Equal([new UnitId(9)], held.Held);
        Assert.False((await cast.AtSelfAsync(character, SkillId.BoneArmor, "test")));
        Assert.Equal(2, input.StandingStill);
        // A key that selected something else: the keys bound again, nothing cast.
        keys.Answer = RightSkillSelection.NotSelected;
        Assert.False((await cast.AtSelfAsync(character, SkillId.FrozenArmor, "test")));
        Assert.Equal(1, failures.Binds);
        Assert.StartsWith("FrozenArmor's key did not select it", Assert.Single(failures.Lines), StringComparison.Ordinal);
    }

    // ---- The bind list, the words ----

    [Fact]
    public void The_bind_list_has_the_ways_round_and_home_first_then_the_attacks_then_the_buffs_and_summons()
    {
        var withBuff = Profiles.Generic(CharacterClass.Necromancer) with
        {
            Skills = new SkillTable([SkillId.Teeth]),
            Buffs = [new BuffSpec(SkillId.BoneArmor, StateId.BoneArmor)],
            Summons = [new SummonSpec(SkillId.ClayGolem) { Units = [MonsterId.ClayGolem] }],
        };
        Assert.Equal([SkillId.TomeOfTownPortal, SkillId.Teeth, SkillId.BoneArmor, SkillId.ClayGolem], SkillTableAttack.SkillsToBind(withBuff, []));
        var sorceress = SkillTableAttack.SkillsToBind(CharacterClass.Sorceress, [SkillId.Teleport]);
        // (The ways round and home first, 17 December 2026: then the attacks.)
        Assert.Equal([SkillId.Teleport, SkillId.TomeOfTownPortal], sorceress.Take(2));
        Assert.Equal(Profiles.FireSorceress.Skills.Attacks, sorceress.Skip(2).Take(Profiles.FireSorceress.Skills.Attacks.Count));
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
        Stats = new StatList([new Stat(StatId.Life, Monster.FullLife)]),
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
