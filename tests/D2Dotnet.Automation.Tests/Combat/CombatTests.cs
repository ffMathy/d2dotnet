using System.Collections.Frozen;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Tests.Diagnostics;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Automation.Tests.Movement;
using D2Dotnet.Automation.Tests.Session;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Files;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;

namespace D2Dotnet.Automation.Tests.Combat;

/// <summary>
/// Stage 34 of the architecture's migration: the first part of the combat moved out of the SampleBot: the monster reads
/// (<see cref="MonsterQueries"/>), the monsters given up on (<see cref="TargetBlacklist"/>), the threats on the way
/// (<see cref="ThreatTracker"/>), the fire, lightning and rays (<see cref="HazardService"/>), the clear shot
/// (<see cref="RangedPositioning"/>), the monsters' stillness (<see cref="MonsterMotionTracker"/>), the choice of the
/// next monster (<see cref="SummonersFirstSelector"/>) and the clear of an area (<see cref="AreaClearer"/>). The ones
/// that ask monstats.txt (summoners, mana drain) are golden facts: they need the installed game's tables.
/// </summary>
public sealed partial class CombatTests
{
    private static readonly Point Here = new(100, 100);

    // ---- MonsterQueries ----

    [Fact]
    public void Enemies_are_the_living_hostile_monsters_in_range_nearest_first()
    {
        var f = new Fixture();
        f.World.Monsters.AddRange(
        [
            Foe(1, new Point(110, 100)),
            Foe(2, new Point(103, 100)),
            Foe(3, new Point(140, 100)), // out of range
            Foe(4, new Point(104, 100), kind: MonsterId.POW), // a freed barbarian
            Foe(5, new Point(105, 100), life: 0), // dead
            Foe(6, new Point(106, 100), kind: MonsterId.Akara), // a town NPC
        ]);
        Assert.Equal([2u, 1u], f.Monsters.Enemies(Here, 20).Select(m => m.Id.Value));
    }

    [Fact]
    public void A_trapped_soul_is_immune_without_asking_the_attack_and_others_ask_it()
    {
        var f = new Fixture();
        Assert.True(f.Monsters.IsImmune(f.Player, Foe(1, Here, kind: MonsterId.TrappedSoul)));
        Assert.Empty(f.Roles.CanHurtAsked);
        Assert.False(f.Monsters.IsImmune(f.Player, Foe(2, Here)));
        f.Roles.Unhurt.Add(new UnitId(3));
        Assert.True(f.Monsters.IsImmune(f.Player, Foe(3, Here)));
        // (What a modifier rolled adds is not there in every game, Stone Skin's to the physical one neither: three Ancients with it fought, 443 s each; run4411 07:55:43.)
        var stone = Foe(4, Here) with { Mods = [(int)MonsterMod.StoneSkin], Stats = new StatList([new Stat(StatId.Life, 100), new Stat(StatId.DamageReduced, 90), new Stat(StatId.MagicResist, 60)]) };
        Assert.Equal([StatId.Life], f.Monsters.AsInEveryGame(stone).Stats.Select(s => s.Id));
        Assert.Equal([2u, 3u], f.Roles.CanHurtAsked.Select(i => i.Value));
    }

    [Fact]
    public void Lightning_enchanted_is_deadly_and_the_attack_costs_mana_unless_it_is_attack()
    {
        var f = new Fixture();
        Assert.True(f.Monsters.IsDeadly(Foe(1, Here, type: MonsterType.Champion, mods: [(int)MonsterMod.LightningEnchanted])));
        Assert.False(f.Monsters.IsDeadly(Foe(2, Here, type: MonsterType.Champion, mods: [(int)MonsterMod.ExtraStrong])));
        Assert.True(MonsterQueries.AttackUsesMana(f.Player with { RightSkill = SkillId.FireBolt }));
        Assert.False(MonsterQueries.AttackUsesMana(f.Player with { RightSkill = SkillId.AttackSkill }));
    }

    [Fact]
    public void The_monster_in_the_way_is_the_nearest_on_the_line_short_of_the_target()
    {
        var target = Foe(1, new Point(110, 100));
        var near = Foe(2, new Point(103, 101));
        var nearer = Foe(3, new Point(102, 100));
        var aside = Foe(4, new Point(105, 104));
        var behind = Foe(5, new Point(115, 100));
        Assert.Equal(3u, MonsterQueries.InTheWay(Here, target, [target, near, nearer, aside, behind])?.Id.Value);
        Assert.Null(MonsterQueries.InTheWay(Here, target, [target, aside, behind]));
        Assert.Null(MonsterQueries.InTheWay(Here, Foe(6, Here), [near])); // (no line at all)
    }

    // ---- TargetBlacklist ----

    [Fact]
    public void A_monster_given_up_on_is_left_for_a_minute()
    {
        var f = new Fixture();
        f.Blacklist.GiveUp(new UnitId(1), TimeSpan.FromMinutes(1));
        Assert.True(f.Blacklist.GivenUp(new UnitId(1)));
        Assert.False(f.Blacklist.GivenUp(new UnitId(2)));
        f.Clock.Fake.Advance(TimeSpan.FromSeconds(61));
        Assert.False(f.Blacklist.GivenUp(new UnitId(1)));
    }

    [Fact]
    public void A_kind_given_up_on_unhurt_three_times_is_hopeless_in_that_area_until_one_is_killed()
    {
        var f = new Fixture();
        var locust = Foe(1, Here, kind: MonsterId.Zombie);
        Assert.Equal(1, f.Blacklist.NoteUnhurt(AreaId.BloodMoor, MonsterId.Zombie));
        Assert.Equal(2, f.Blacklist.NoteUnhurt(AreaId.BloodMoor, MonsterId.Zombie));
        Assert.False(f.Blacklist.Hopeless(f.Player, locust));
        Assert.Equal(3, f.Blacklist.NoteUnhurt(AreaId.BloodMoor, MonsterId.Zombie));
        Assert.True(f.Blacklist.Hopeless(f.Player, locust));
        Assert.False(f.Blacklist.Hopeless(f.Player, locust with { Type = MonsterType.Unique })); // (a unique is still fought)
        Assert.False(f.Blacklist.Hopeless(f.Player with { Area = AreaId.ColdPlains }, locust));
        f.Blacklist.NoteKilled(AreaId.BloodMoor, MonsterId.Zombie);
        Assert.False(f.Blacklist.Hopeless(f.Player, locust));
    }

    [Fact]
    public void A_super_unique_killed_is_known_until_the_game_ends_another_of_its_kind_is_not_taken_for_it()
    {
        var f = new Fixture();
        f.Blacklist.NoteKilled(AreaId.ChaosSanctuary, Foe(1, Here, kind: MonsterId.VenomLord));
        Assert.True(f.Blacklist.WasKilled(AreaId.ChaosSanctuary, MonsterId.VenomLord));
        Assert.False(f.Blacklist.WasKilled(36));
        f.Blacklist.NoteKilled(AreaId.ChaosSanctuary, Foe(2, Here, kind: MonsterId.VenomLord) with { SuperUniqueId = 36 });
        Assert.True(f.Blacklist.WasKilled(36));
        f.Blacklist.ForgetGame();
        Assert.False(f.Blacklist.WasKilled(36));
    }

    // ---- ThreatTracker ----

    [Fact]
    public void A_monster_ahead_and_close_is_oncoming_and_one_behind_is_not()
    {
        var f = new Fixture();
        f.World.Monsters.AddRange([Foe(1, new Point(110, 101)), Foe(2, new Point(90, 100))]);
        var oncoming = f.Threats.Oncoming(Here, new Point(150, 100), path: null);
        Assert.Equal([1u], oncoming.Select(m => m.Id.Value));
    }

    [Fact]
    public void A_monster_further_ahead_is_oncoming_once_it_has_moved_towards_them()
    {
        var f = new Fixture();
        f.World.Monsters.Add(Foe(1, new Point(122, 100)));
        Assert.Empty(f.Threats.Oncoming(Here, new Point(150, 100), path: null)); // seen first, 22 off
        f.Clock.Fake.Advance(TimeSpan.FromMilliseconds(500));
        f.World.Monsters[0] = Foe(1, new Point(119, 100));
        Assert.Equal([1u], f.Threats.Oncoming(Here, new Point(150, 100), path: null).Select(m => m.Id.Value));
        // One walking away is not.
        f.Clock.Fake.Advance(TimeSpan.FromMilliseconds(500));
        f.World.Monsters[0] = Foe(1, new Point(123, 100));
        Assert.Empty(f.Threats.Oncoming(Here, new Point(150, 100), path: null));
    }

    [Fact]
    public void A_monster_near_the_path_ahead_is_in_front_even_off_the_straight_line()
    {
        var f = new Fixture();
        // The path turns south: a monster by it, 10 off, is ahead though the target lies east.
        var path = Enumerable.Range(1, 30).Select(i => new Point(100, 100 + i)).ToList();
        f.World.Monsters.Add(Foe(1, new Point(103, 110)));
        Assert.Equal([1u], f.Threats.Oncoming(Here, new Point(150, 100), path).Select(m => m.Id.Value));
    }

    [Fact]
    public void A_monster_to_fight_is_one_in_range_the_character_can_hurt_with_a_clear_line()
    {
        var f = new Fixture();
        Assert.False(f.Threats.MonsterToFight());
        f.World.Monsters.Add(Foe(1, new Point(110, 100)));
        Assert.True(f.Threats.MonsterToFight());
        f.Roles.Unhurt.Add(new UnitId(1));
        Assert.False(f.Threats.MonsterToFight());
        // A wall between them: not one to stop the step for (the grid the walk made).
        f.Roles.Unhurt.Clear();
        f.Roles.Known = Walled(105, 106);
        Assert.False(f.Threats.MonsterToFight());
    }

    // ---- HazardService ----

    [Fact]
    public void Enemy_fire_on_the_ground_is_seen_and_their_own_is_not()
    {
        var f = new Fixture();
        f.World.Missiles.AddRange(
        [
            Fire(1, new Point(102, 100), "firewall"), // a sorceress's own Fire Wall
            Fire(2, new Point(104, 100), "flamefront"),
            Fire(3, new Point(150, 100), "flamefront"), // beyond 45
        ]);
        Assert.Equal([new Point(104, 100)], f.Hazards.GroundFire());
        Assert.Contains($"Fire on the ground: flamefront at {new Point(104, 100)} (4 from them).", f.HazardLines.Lines);
        f.Hazards.GroundFire();
        Assert.Single(f.HazardLines.Lines, l => l.StartsWith("Fire on the ground", StringComparison.Ordinal)); // (each kind once)
        // Another class's own fire wall would hurt them.
        f.Roles.Character = f.Roles.Character with { Class = CharacterClass.Necromancer };
        Assert.Equal(2, f.Hazards.GroundFire().Count);
    }

    [Fact]
    public async Task The_character_steps_out_of_fire_to_a_spot_five_from_it()
    {
        var f = new Fixture();
        Assert.False((await f.Hazards.StepOutOfFireAsync(f.Player)));
        f.World.Missiles.Add(Fire(1, new Point(101, 100), "flamefront"));
        string? told = null;
        f.Movement.OnEscape = () => told = f.Reporter.Step;
        Assert.True((await f.Hazards.StepOutOfFireAsync(f.Player)));
        var to = Assert.Single(f.Movement.Escapes);
        Assert.True(to.DistanceTo(new Point(101, 100)) >= 5);
        Assert.Equal("stepping out of the fire", told);
    }

    // (Eight Venom Lords about, a hop 5 off out of a stream, and 100 % to 47 % among them: run4028 21:56:54, 24 December 2026.)
    [Theory]
    [InlineData(4, true)]
    [InlineData(3, false)]
    public async Task Out_of_a_fire_with_a_pack_round_them_the_hop_goes_clear_of_the_pack_too(int about, bool clear)
    {
        var f = new Fixture();
        f.World.Missiles.Add(Fire(1, new Point(101, 100), "flamefront"));
        Point[] at = [new(104, 100), new(104, 104), new(100, 105), new(97, 103)];
        f.World.Monsters.AddRange(at.Take(about).Select((p, i) => Foe((uint)(20 + i), p)));
        Assert.True(await f.Hazards.StepOutOfFireAsync(f.Player));
        var to = Assert.Single(f.Movement.Escapes);
        Assert.True(to.DistanceTo(new Point(101, 100)) >= 5);
        Assert.Equal(clear, at.Take(about).All(p => p.DistanceTo(to) >= OutOfThePack.Clear));
    }

    // (Doom Knights on every side, no spot 13 clear of all: 3 off beside them it went, and dead a second later; run4034 22:46:21, 24 December 2026.)
    [Fact]
    public async Task Out_of_a_fire_among_monsters_everywhere_the_hop_goes_to_the_clearest_spot_there_is()
    {
        var f = new Fixture();
        f.World.Missiles.Add(Fire(1, new Point(101, 100), "flamefront"));
        List<Point> at = [new(104, 100), new(104, 104), new(100, 105), new(97, 103)];
        for (var x = -48; x <= 48; x += 16)
            for (var y = -48; y <= 48; y += 16)
                if ((x, y) != (0, 0))
                    at.Add(new Point(100 + x, 100 + y));
        f.World.Monsters.AddRange(at.Select((p, i) => Foe((uint)(20 + i), p)));
        Assert.True(await f.Hazards.StepOutOfFireAsync(f.Player));
        var to = Assert.Single(f.Movement.Escapes);
        Assert.True(to.DistanceTo(f.Player.Position) >= 10);
        Assert.All(at, p => Assert.True(p.DistanceTo(to) >= OutOfThePack.DeadlyClear));
    }

    // (Their portal just up, a walk 12 off out of a Venom Lord's stream, and dead a step short of it: run4003 13:49:07, 24 December 2026.)
    [Fact]
    public async Task Beside_their_open_portal_the_character_goes_in_rather_than_step_far_out_of_a_fire()
    {
        var f = new Fixture();
        f.World.Missiles.Add(Fire(1, new Point(101, 100), "flamefront"));
        using (f.Hazards.OnTheWayHome(new Point(102, 100)))
        {
            Assert.False(await f.Hazards.StepOutOfFireAsync(f.Player));
            Assert.Empty(f.Movement.Escapes);
        }

        f.Clock.Fake.Advance(TimeSpan.FromSeconds(1));
        // A portal still far off is no reason to burn on the way to it.
        using (f.Hazards.OnTheWayHome(new Point(125, 100)))
            Assert.True(await f.Hazards.StepOutOfFireAsync(f.Player));
        Assert.Single(f.Movement.Escapes);
    }

    // (17 from it at 56 %, and 16 steps the other way: run4585 11:32:01, 31 December 2026.)
    [Fact]
    public async Task On_the_way_to_their_portal_a_step_out_of_a_fire_leads_on_to_it()
    {
        var f = new Fixture();
        f.World.Missiles.Add(Fire(1, new Point(101, 100), "flamefront"));
        var portal = new Point(117, 100);
        using (f.Hazards.OnTheWayHome(portal))
            Assert.True(await f.Hazards.StepOutOfFireAsync(f.Player));
        Assert.True(Assert.Single(f.Movement.Escapes).DistanceTo(portal) < f.Player.Position.DistanceTo(portal));
    }

    // (Three steps aside in seven seconds on a run, and eighteen monsters about them: run4611 16:07:38-16:07:45, 1 January 2027.)
    [Theory]
    [InlineData(true, 1, false, false)] // on along a way that leads out of it
    [InlineData(true, 1, true, true)] // not in a fight's round
    [InlineData(false, 1, false, true)] // one who teleports is out of it at once
    [InlineData(true, 0, false, true)] // a way that ends in it
    public async Task Walking_on_out_of_a_fire_no_step_aside_is_made(bool onFoot, int step, bool fighting, bool aside)
    {
        var f = new Fixture { Way = [.. Enumerable.Range(0, 20).Select(i => new Point(100 + i * step, 100))] };
        f.Movement.OnFoot = onFoot;
        f.World.Missiles.Add(Fire(1, new Point(101, 100), "flamefront"));
        Assert.Equal(aside, await f.Hazards.StepOutAsync(f.Player, fighting, CancellationToken.None));
        Assert.Equal(aside ? 1 : 0, f.Movement.Escapes.Count);
    }

    [Fact]
    public async Task Lightning_is_dodged_off_a_boss_line_at_most_every_six_tenths_of_a_second()
    {
        var f = new Fixture();
        Assert.False((await f.Hazards.DodgeLightningAsync(f.Player)));
        f.World.Missiles.Add(Bolt(1, new Point(102, 100)));
        var boss = Foe(9, new Point(90, 100), type: MonsterType.Unique);
        Assert.True((await f.Hazards.DodgeLightningAsync(f.Player, boss)));
        var to = Assert.Single(f.Movement.Escapes);
        Assert.True(to.DistanceTo(new Point(102, 100)) >= 7);
        Assert.True(HazardService.FromRay(boss.Position, Here, to) >= 6 && to.DistanceTo(boss.Position) >= 12);
        Assert.Contains("out of the lightning", f.Reporter.Told);
        Assert.False((await f.Hazards.DodgeLightningAsync(f.Player, boss)));
        f.Clock.Fake.Advance(TimeSpan.FromMilliseconds(600));
        Assert.True((await f.Hazards.DodgeLightningAsync(f.Player, boss)));
    }

    // (Out of the bolts and in among five Doom Knights, 100 % to 36 % life: run4042 00:11:34, 25 December 2026.)
    [Fact]
    public async Task Lightning_is_dodged_away_from_the_other_monsters_never_into_a_pack()
    {
        var f = new Fixture();
        f.World.Missiles.Add(Bolt(1, new Point(102, 100)));
        f.World.Monsters.AddRange([Foe(1, new Point(90, 98)), Foe(2, new Point(90, 100)), Foe(3, new Point(90, 102))]);
        Assert.True(await f.Hazards.DodgeLightningAsync(f.Player));
        var to = Assert.Single(f.Movement.Escapes);
        Assert.All(f.World.Monsters, m => Assert.True(m.Position.DistanceTo(to) > OutOfThePack.Close));
        // A pack on every side: from where the character stands.
        f.Clock.Fake.Advance(TimeSpan.FromSeconds(10));
        f.World.Monsters.Clear();
        f.World.Monsters.AddRange(from x in Enumerable.Range(0, 20) from y in Enumerable.Range(0, 20) select Foe((uint)(100 + 20 * x + y), new Point(60 + 4 * x, 60 + 4 * y)));
        Assert.False(await f.Hazards.DodgeLightningAsync(f.Player));
    }

    // (Seven steps aside in nine seconds from a portal just opened, and it stood 31 off at 50 % life: run4502 08:10:22-08:10:32, 30 December 2026.)
    [Theory]
    [InlineData(12, true)]
    [InlineData(40, false)] // too far to be a way out: the nearest spot, wherever
    public async Task Steps_out_of_lightning_and_off_who_throws_it_stay_by_their_own_portal(int off, bool stays)
    {
        var home = new Point(100, 100 + off);
        var f = new Fixture { Home = home };
        f.World.Missiles.Add(Bolt(1, new Point(102, 104)));
        Assert.True(await f.Hazards.DodgeLightningAsync(f.Player));
        Assert.Equal(stays, Assert.Single(f.Movement.Escapes).DistanceTo(home) <= ByOwnPortal.Near);
    }

    // (Seven steps out of a bolt with six of Pitspawn Fouldog's guard 6 to 18 off, all throwing lightning, and dead a second later: run4227 06:17:26, 27 December 2026.)
    [Theory]
    [InlineData(1, false)] // one alone: a few steps out of the bolt
    [InlineData(4, true)]
    public async Task Lightning_from_several_is_left_by_a_whole_hop(int throwers, bool far)
    {
        var f = new Fixture();
        f.World.Missiles.Add(Bolt(1, new Point(102, 100)));
        f.World.Monsters.AddRange(Enumerable.Range(0, throwers).Select(i => Foe((uint)(i + 1), new Point(114, 97 + 2 * i))));
        Assert.True(await f.Hazards.DodgeLightningAsync(f.Player));
        var to = Assert.Single(f.Movement.Escapes);
        Assert.Equal(far, f.World.Monsters.Min(m => m.Position.DistanceTo(to)) >= 20);
    }

    [Fact]
    public void A_ray_is_the_line_ahead_of_its_caster_and_fire_reaches_three()
    {
        var caster = new Point(0, 0);
        Assert.Equal(4, HazardService.FromRay(caster, new Point(10, 0), new Point(5, 4)), 3);
        Assert.Equal(5, HazardService.FromRay(caster, new Point(10, 0), new Point(-3, 4)), 3); // behind: from the caster
        Assert.True(HazardService.InFire(new Point(2, 0), [caster]));
        Assert.False(HazardService.InFire(new Point(3, 0), [caster]));
    }

    // ---- RangedPositioning ----

    [Fact]
    public void The_way_to_a_clear_shot_ends_in_range_with_the_line_free()
    {
        var f = new Fixture();
        var target = Foe(1, new Point(125, 100));
        var blocker = Foe(2, new Point(110, 100));
        var way = f.Positioning.WayToClearShot(Open(), target, [target, blocker]);
        Assert.NotNull(way);
        var spot = way[^1];
        Assert.InRange(spot.DistanceTo(target.Position), 8, RangedPositioning.CastRange - 1);
        Assert.True(spot.DistanceTo(blocker.Position) >= 3);
        Assert.Null(MonsterQueries.InTheWay(spot, target, [blocker]));
        Assert.True(way.Count <= 16);
    }

    [Fact]
    public void Past_normal_the_clear_shot_keeps_further_from_the_pack()
    {
        var f = new Fixture();
        f.Roles.KnownAct = new GeneratedAct { Difficulty = Difficulty.Nightmare };
        var target = Foe(1, new Point(118, 100), type: MonsterType.Unique);
        var minion = Foe(2, new Point(118, 104), type: MonsterType.Minion);
        var spot = f.Positioning.WayToClearShot(Open(), target, [target, minion])?[^1];
        Assert.NotNull(spot);
        Assert.True(spot.Value.DistanceTo(target.Position) >= 10);
        Assert.True(spot.Value.DistanceTo(minion.Position) >= 8);
    }

    // ---- MonsterMotionTracker ----

    [Fact]
    public void A_monster_stands_still_once_seen_for_four_tenths_of_a_second_without_moving_far()
    {
        var clock = new FakeClock();
        var motion = new MonsterMotionTracker(clock.Time);
        var zombie = Foe(1, Here);
        Assert.False(motion.StandsStill(zombie)); // never seen
        motion.Observe([zombie]);
        Assert.False(motion.StandsStill(zombie)); // seen just now
        clock.Fake.Advance(TimeSpan.FromMilliseconds(400));
        motion.Observe([zombie with { Position = new Point(101, 101) }]);
        Assert.True(motion.StandsStill(zombie with { Position = new Point(101, 101) }));
        Assert.False(motion.StandsStill(zombie with { Position = new Point(104, 100) })); // moved 4
        // Seen again after three seconds: the old sightings are dropped, and it has not stood long enough.
        clock.Fake.Advance(TimeSpan.FromSeconds(3));
        motion.Observe([zombie]);
        Assert.False(motion.StandsStill(zombie));
    }

    // ---- AreaClearer ----

    [GoldenFact]
    public async Task A_lightning_enchanted_pack_below_level_thirteen_is_fought_all_the_same()
    {
        // (Once left the game on the forecast alone; the user, 17 December 2026: "We should never chicken out just based on
        // predictions." The character leaves on what is really taken from them.)
        var f = new Fixture(GoldenGame.Install!.Data);
        f.World.Monsters.Add(Foe(1, new Point(110, 100), type: MonsterType.Champion, mods: [(int)MonsterMod.LightningEnchanted]));
        await f.Clearer(new Nearest()).FightNearbyAsync(20);
        Assert.NotEmpty(f.Roles.Fights);
    }

    [Fact]
    public async Task Nothing_to_fight_leaves_the_step_as_it_was()
    {
        var f = new Fixture();
        f.Reporter.Step = "walking to Akara";
        await f.Clearer(new Nearest()).FightNearbyAsync(20);
        Assert.Equal("walking to Akara", f.Reporter.Step);
        Assert.Empty(f.Roles.Fights);
    }

    // (Durance of Hate, 14 December 2026, 23:54:39: hopped clear of two dolls, one 19 off and on the run; nothing within 18, so
    // the fight was over and the character picked up what lay there: 300 of their 771 a second later.)
    [GoldenFact]
    public async Task One_on_the_run_to_blow_up_is_fought_from_afar_and_again_after_a_hop_from_it()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.World.Monsters.AddRange(
        [
            Foe(1, new Point(122, 100), kind: MonsterId.UndeadStygianDoll) with { Mode = 2 },
            Foe(2, new Point(124, 100), kind: MonsterId.UndeadStygianDoll) with { Mode = 1 }, // (standing yet)
            Foe(3, new Point(123, 100), kind: MonsterId.StygianDoll) with { Mode = 2 },       // (does not blow up)
        ]);
        f.Roles.OnFight = (id, _) =>
        {
            if (f.Roles.Fights.Count == 3)
                f.World.Monsters.RemoveAll(m => m.Id == id);
        };
        Assert.Equal([1u], f.Monsters.ComingToBurst(new Point(100, 100)).Select(m => m.Id.Value));
        await f.Clearer(new Nearest()).FightNearbyAsync(18);
        Assert.Equal([1u, 1u, 1u], f.Roles.Fights.Select(x => x.Id.Value));
    }

    // (One nobody can kill is not shot at for ever.)
    [GoldenFact]
    public async Task One_that_keeps_coming_to_blow_up_is_left_after_six_fights()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.World.Monsters.Add(Foe(1, new Point(122, 100), kind: MonsterId.UndeadStygianDoll) with { Mode = 2 });
        f.Roles.OnFight = (_, _) => { };
        await f.Clearer(new Nearest()).FightNearbyAsync(18);
        Assert.Equal(6, f.Roles.Fights.Count);
    }

    [GoldenFact]
    public async Task Each_monster_is_fought_once_a_round_summoners_first_and_up_to_three_times_and_bosses_longer()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.World.Monsters.AddRange(
        [
            Foe(1, new Point(104, 100), kind: MonsterId.Fallen),
            Foe(2, new Point(112, 100), kind: MonsterId.FallenShaman),
            Foe(3, new Point(108, 100), kind: MonsterId.Fallen, type: MonsterType.Champion),
            Foe(4, new Point(125, 100), kind: MonsterId.Fallen), // beyond the range
            Foe(5, new Point(126, 100), kind: MonsterId.FallenShaman), // a summoner further: gone for
        ]);
        f.Roles.OnFight = (_, _) => { }; // none dies: each is fought once a round
        f.Reporter.Step = "clearing the Den";
        await f.Clearer(new SummonersFirstSelector(f.Monsters)).FightNearbyAsync(20);
        // (A fight with one that raises the others can end short, with a hop out of the pack: it stays the first to fight.)
        Assert.Equal([(2u, 30), (2u, 30), (2u, 30), (5u, 30), (5u, 30), (5u, 30), (1u, 12), (3u, 30)], f.Roles.Fights.Select(x => (x.Id.Value, x.Seconds)));
        Assert.Equal("clearing the Den", f.Reporter.Step);
    }

    // (Every other fight is left for one that curses: struck off after a hop from it, five Venom Lords' fights were left for it with nothing
    // cast, 87 % to 41 %, the Chaos Sanctuary, run4034 22:44:29, 24 December 2026.)
    [GoldenFact]
    public async Task One_that_curses_stays_the_first_to_fight_as_one_that_raises_the_others_does()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.World.Monsters.AddRange(
        [
            Foe(1, new Point(104, 100), kind: MonsterId.VenomLord),
            Foe(2, new Point(112, 100), kind: MonsterId.OblivionKnight),
        ]);
        f.Roles.OnFight = (id, _) =>
        {
            if (f.Roles.Fights.Count == 2) // (hopped away from without a shot once, killed then)
                f.World.Monsters.RemoveAll(m => m.Id == id);
        };
        await f.Clearer(new SummonersFirstSelector(f.Monsters)).FightNearbyAsync(20);
        Assert.Equal([2u, 2u, 1u], f.Roles.Fights.Select(x => x.Id.Value));
    }

    [GoldenFact]
    public void A_spell_goes_for_the_mana_drainer_before_the_nearer_monster()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var zombie = Foe(1, new Point(104, 100));
        var ghost = Foe(2, new Point(112, 100), kind: MonsterId.Ghost);
        var selector = new SummonersFirstSelector(f.Monsters);
        Assert.Equal(2u, selector.Next(f.Player with { RightSkill = SkillId.FireBolt }, Open(), [zombie, ghost])?.Id.Value);
        Assert.Equal(1u, selector.Next(f.Player with { RightSkill = SkillId.AttackSkill }, Open(), [zombie, ghost])?.Id.Value);
        // A clear line before a blocked one, nearer or not: a wall at column 102 by the nearer, none on the way south.
        var south = Foe(3, new Point(100, 112));
        Assert.Equal(3u, selector.Next(f.Player with { RightSkill = SkillId.AttackSkill }, Walled(102, 103, 95, 106), [zombie, south])?.Id.Value);
    }

    [GoldenFact]
    public void One_the_character_hardly_hurts_is_fought_after_the_others_and_before_a_barricade()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var (hard, zombie, wall) = (Foe(1, new Point(104, 100)), Foe(2, new Point(112, 100)), Foe(3, new Point(102, 100), kind: MonsterId.BarricadeWallRight));
        var selector = new SummonersFirstSelector(f.Monsters) { Beyond = (_, m) => m.Id == hard.Id };
        Assert.Equal(zombie, selector.Next(f.Player, Open(), [wall, hard, zombie]));
        Assert.Equal(hard, selector.Next(f.Player, Open(), [wall, hard]));
    }

    // (A unique Cantor immune to lightning, 31 s of Fire Blast while Thrashers came: run4455 20:07:20, 29 December 2026.)
    [GoldenTheory]
    [InlineData(MonsterType.Unique, 50, true)]
    [InlineData(MonsterType.Unique, 12, false)] // killed in good time: fought to its end
    [InlineData(MonsterType.SuperUnique, 50, false)] // a boss a quest is for
    public void A_unique_hardly_hurt_is_left_for_those_the_character_can_kill(MonsterType type, double takes, bool left)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var (hard, zombie) = (Foe(1, new Point(104, 100), type: type), Foe(2, new Point(108, 100)));
        var selector = new SummonersFirstSelector(f.Monsters) { SecondsToKill = (_, m) => m.Id == hard.Id ? takes : 3 };
        Assert.Equal(left ? zombie : hard, selector.Next(f.Player, Open(), [hard, zombie]));
        Assert.Equal(hard, selector.Next(f.Player, Open(), [hard]));
        Assert.Equal(left, selector.HardlyHurt(f.Player, hard));
    }

    // (A unique Urdar immune to lightning before its three minions, 3 % of its life in 30 s: run4480 01:58:48-01:59:18, 30 December 2026.)
    [GoldenTheory]
    [InlineData(200, 40, true)]
    [InlineData(double.PositiveInfinity, 40, true)]
    [InlineData(60, 40, false)] // much the same work: the nearer one
    [InlineData(double.PositiveInfinity, double.PositiveInfinity, false)]
    public void Of_those_hardly_hurt_one_that_takes_much_longer_goes_last(double takes, double others, bool last)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var (hard, minion) = (Foe(1, new Point(104, 100), type: MonsterType.Unique), Foe(2, new Point(108, 100), type: MonsterType.Unique));
        var selector = new SummonersFirstSelector(f.Monsters) { SecondsToKill = (_, m) => m.Id == hard.Id ? takes : others };
        Assert.Equal(last ? minion : hard, selector.Next(f.Player, Open(), [hard, minion]));
        Assert.Equal(last, selector.GoesBeforeHardlyHurt(f.Player, hard, minion));
        Assert.False(selector.GoesBeforeHardlyHurt(f.Player, minion, hard));
    }

    [GoldenFact]
    public void A_barricade_is_fought_after_all_that_can_hurt_them()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var wall = Foe(1, new Point(104, 100), kind: MonsterId.BarricadeWallRight);
        var zombie = Foe(2, new Point(112, 100));
        var selector = new SummonersFirstSelector(f.Monsters);
        Assert.Equal(2u, selector.Next(f.Player, Open(), [wall, zombie])?.Id.Value);
        Assert.Equal(1u, selector.Next(f.Player, Open(), [wall])?.Id.Value);
        // Nor is the one fought left for the barricade beside them.
        f.World.Monsters.AddRange([wall, zombie]);
        Assert.Null(AnotherTarget.Instead(f.Monsters, null, f.Player, zombie, Open(), 6));
    }

    // (Two visits to Baal's chamber spent on the copy, Baal at 75 % beside it: run4413 09:08:48-09:09:49, 29 December 2026.)
    [GoldenFact]
    public void Baals_copy_is_fought_after_all_others_and_Baal_is_not_left_for_it()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var (copy, tentacle, baal) = (Foe(1, new Point(104, 100), kind: MonsterId.BaalCrabClone), Foe(2, new Point(100, 106), kind: MonsterId.BaalTentacle4), Foe(3, new Point(116, 100), kind: MonsterId.BaalCrab));
        var selector = new SummonersFirstSelector(f.Monsters);
        Assert.Equal(tentacle.Id, selector.Next(f.Player, Open(), [copy, tentacle])?.Id);
        Assert.Equal(baal.Id, selector.Next(f.Player, Open(), [copy, baal])?.Id);
        f.World.Monsters.AddRange([copy, baal]);
        Assert.Null(AnotherTarget.Instead(f.Monsters, null, f.Player, baal, Open(), 6));
    }

    // (Korlic, 78 s to kill and always the nearest, took most of the fight from Talic, 16 s; run4264 15:59:59, 27 December 2026.)
    // (Run4303 03:38:00, 28 December 2026.)
    [GoldenTheory]
    [InlineData(18, 18, 9, true)] // nearly dead, in reach of a spell
    [InlineData(60, 18, 9, false)] // not so near its end
    [InlineData(18, 28, 9, false)] // too far for a spell from here
    [InlineData(18, 18, 4, false)] // the other one beside the character
    [InlineData(18, 5, 4, true)] // both are
    public void One_nearly_dead_goes_before_one_at_full_life(int life, int off, int other, bool first)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var dying = Foe(1, new Point(100 + off, 100), life: (Monster.FullLife * life + 99) / 100);
        var whole = Foe(2, new Point(100, 100 + other), life: Monster.FullLife);
        Assert.Equal(first ? dying.Id : whole.Id, new SummonersFirstSelector(f.Monsters).Next(f.Player, Open(), [whole, dying])?.Id);
    }

    [Theory]
    [InlineData(MonsterType.SuperUnique, 78, true)] // much longer: the target is kept
    [InlineData(MonsterType.SuperUnique, 21, false)] // about as long: the one in reach
    [InlineData(MonsterType.Normal, 78, false)] // no boss: whatever is in reach
    public void A_boss_is_not_left_for_a_nearer_one_that_takes_much_longer_to_kill(MonsterType nearType, double nearTakes, bool kept)
    {
        var f = new Fixture();
        var target = Foe(1, new Point(125, 100), type: MonsterType.SuperUnique);
        var near = Foe(2, new Point(110, 100), type: nearType);
        var selector = new SummonersFirstSelector(f.Monsters) { SecondsToKill = (_, m) => m.Id == near.Id ? nearTakes : 16 };
        Assert.Equal(kept, selector.TakesMuchLonger(f.Player, target, near));
    }

    [GoldenFact]
    public void A_boss_out_of_reach_is_not_left_for_a_nearer_one_that_takes_much_longer_to_kill()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var target = Foe(1, new Point(125, 100), type: MonsterType.SuperUnique);
        var near = Foe(2, new Point(110, 100), type: MonsterType.SuperUnique);
        f.World.Monsters.AddRange([target, near]);
        var takes = 78.0;
        var selector = new SummonersFirstSelector(f.Monsters) { SecondsToKill = (_, m) => m.Id == near.Id ? takes : 16 };
        Assert.Null(AnotherTarget.Instead(f.Monsters, null, f.Player, target, Open(), 20, selector: selector));
        takes = 21;
        Assert.Equal(near.Id, AnotherTarget.Instead(f.Monsters, null, f.Player, target, Open(), 20, selector: selector)?.Id);
    }

    // (The Grand Vizier's Storm Casters fought by turns, a cast each, and healed: run4512 11:39:21-11:39:28, 30 December 2026.)
    [GoldenTheory]
    [InlineData(35, 100, 2)] // the half dead one in range, not the nearest
    [InlineData(70, 100, 1)] // much the same work: the nearest
    [InlineData(80, 20, 0)] // the target itself, a step out of range and nearly dead: gone to
    public void Of_those_in_range_whom_the_character_hardly_hurts_one_much_sooner_dead_is_fought(double second, double target, uint fought)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var (near, other, far) = (Foe(1, new Point(106, 100), type: MonsterType.Unique), Foe(2, new Point(100, 110), type: MonsterType.Unique), Foe(3, new Point(116, 100), type: MonsterType.Unique));
        f.World.Monsters.AddRange([near, other, far]);
        var selector = new SummonersFirstSelector(f.Monsters) { SecondsToKill = (_, m) => m.Id == near.Id ? 90 : m.Id == other.Id ? second : target };
        Assert.Equal(fought, AnotherTarget.Instead(f.Monsters, null, f.Player, far, Open(), 14, selector: selector)?.Id.Value ?? 0);
    }

    [GoldenFact]
    public void A_summoner_behind_a_wall_waits_for_those_the_character_can_shoot()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var shaman = Foe(1, new Point(108, 100), kind: MonsterId.FallenShaman);
        var zombie = Foe(2, new Point(100, 112));
        var selector = new SummonersFirstSelector(f.Monsters);
        Assert.Equal(1u, selector.Next(f.Player, Open(), [zombie, shaman])?.Id.Value);
        Assert.Equal(2u, selector.Next(f.Player, Walled(102, 103, 95, 106), [zombie, shaman])?.Id.Value);
    }

    [GoldenFact]
    public async Task Given_up_hopeless_immune_and_unworthy_monsters_are_not_fought()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.World.Monsters.AddRange([Foe(1, new Point(104, 100)), Foe(2, new Point(105, 100)), Foe(3, new Point(106, 100)), Foe(4, new Point(107, 100))]);
        f.Blacklist.GiveUp(new UnitId(1), TimeSpan.FromMinutes(1));
        f.Roles.Unhurt.Add(new UnitId(2));
        var fought = new List<uint>();
        f.Roles.OnFight = (id, _) => fought.Add(id.Value);
        await f.Clearer(new Nearest()).FightNearbyAsync(20, m => m.Id.Value != 4);
        Assert.Equal([3u], fought);
        Assert.Equal([(3u, 12)], f.Roles.Fights.Select(x => (x.Id.Value, x.Seconds))); // (a plain monster: 12 seconds)
    }

    // (Witch Doctor Endugu's pack at Khalim's Brain: got clear of 20 times in 70 s, their mercenary dead; run3863, 22 December 2026.)
    [GoldenFact]
    public async Task Immunes_in_the_way_twice_send_them_to_town_for_their_dead_mercenary_and_those_passed_by_do_not()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.World.Monsters.Add(Foe(1, new Point(103, 100)));
        f.Roles.Unhurt.Add(new UnitId(1));
        var asked = 0;
        AreaClearer Clearer(bool dead, string? why) => new(f.Monsters, f.Blacklist, new Nearest(), f.Roles.Heart, f.Roles, f.Roles, RecordingBus.Over(f.Roles), f.Reporter)
        {
            Clock = f.Clock, Movement = f.Movement, Mercenary = new D2Dotnet.Automation.Town.MercenaryState { MercenaryDead = dead },
            BringBack = () => { asked++; return why; },
        };
        var clearer = Clearer(dead: true, "their mercenary is dead");
        await clearer.FightNearbyAsync(20);
        Assert.Equal(0, asked); // (once: passed by)
        f.Clock.Fake.Advance(TimeSpan.FromSeconds(40));
        await clearer.FightNearbyAsync(20);
        Assert.Equal(0, asked); // (long after)
        f.Clock.Fake.Advance(TimeSpan.FromSeconds(5));
        var town = await Assert.ThrowsAsync<NeedTownException>(() => clearer.FightNearbyAsync(20));
        Assert.Contains("their mercenary is dead", town.Message, StringComparison.Ordinal);
        // Not worth a stop, the character on the way past them: no hop back to get clear of them. (Radament's Lair, run4015, 24 December 2026.)
        await clearer.FightNearbyAsync(20, _ => false);
        Assert.Equal(1, asked);
        // Not to be brought back (no gold, or fetched lately): on without them.
        var poor = Clearer(dead: true, null);
        await poor.FightNearbyAsync(20);
        await poor.FightNearbyAsync(20);
        Assert.Equal(2, asked);
    }

    // (One swarm of Black Locusts, 25 s of stepping back from it at full life; run4328 08:43:10-08:43:35, 28 December 2026.)
    [GoldenTheory]
    [InlineData(1, 100, false)]
    [InlineData(3, 95, false)]
    [InlineData(1, 90, true)] // (it takes life)
    [InlineData(4, 100, true)] // (a pack)
    public async Task A_few_immunes_that_take_no_life_are_not_got_clear_of(int immunes, int life, bool clear)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.Roles.Character = f.Roles.Character with { Stats = new StatList([new Stat(StatId.Life, life * 256), new Stat(StatId.MaxLife, 100 * 256)]) };
        for (var i = 1u; i <= immunes; i++)
        {
            f.World.Monsters.Add(Foe(i, new Point(103, 98 + (int)i)));
            f.Roles.Unhurt.Add(new UnitId(i));
        }

        var vitals = new D2Dotnet.Automation.Survival.VitalsHistory();
        vitals.Add(f.Clock.Fake.GetUtcNow().UtcDateTime - TimeSpan.FromSeconds(2), 100);
        var log = new D2Dotnet.Automation.Tests.Movement.ListLogger<AreaClearer>();
        await new AreaClearer(f.Monsters, f.Blacklist, new Nearest(), f.Roles.Heart, f.Roles, f.Roles, RecordingBus.Over(f.Roles), f.Reporter)
        {
            Vitals = vitals, Clock = f.Clock, Movement = f.Movement, Logger = log,
        }.FightNearbyAsync(20);
        Assert.Equal(clear, log.Lines.Any(l => l.Contains("Got clear of", StringComparison.Ordinal)));
    }

    // (To and fro by the way in, five times in 25 s; run4427 12:38:36-12:38:54, 29 December 2026.)
    [GoldenTheory]
    [InlineData(160, 100)]
    [InlineData(40, 100)]
    [InlineData(100, 160)]
    [InlineData(100, 40)]
    public async Task Immunes_are_got_clear_of_on_along_the_way_walked(int x, int y)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        for (var i = 1u; i <= 4; i++)
        {
            f.World.Monsters.Add(Foe(i, new Point(99 + (int)i, 101)));
            f.Roles.Unhurt.Add(new UnitId(i));
        }

        f.Roles.Travelling = true;
        var end = new Point(x, y);
        var log = new D2Dotnet.Automation.Tests.Movement.ListLogger<AreaClearer>();
        await new AreaClearer(f.Monsters, f.Blacklist, new Nearest(), f.Roles.Heart, f.Roles, f.Roles, RecordingBus.Over(f.Roles), f.Reporter)
        {
            Clock = f.Clock, Movement = f.Movement, Logger = log, Way = () => [new Point(100, 100), end],
        }.FightNearbyAsync(20);
        var line = Assert.Single(log.Lines, l => l.Contains("Got clear of", StringComparison.Ordinal));
        var at = System.Text.RegularExpressions.Regex.Match(line, @"X = (\d+), Y = (\d+)");
        var to = new Point(int.Parse(at.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture), int.Parse(at.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture));
        Assert.True(to.DistanceTo(end) < new Point(100, 100).DistanceTo(end), line);
    }

    // (WorldKillers of the River of Flame, picked again and again while the mana to hop on was back; run3994 11:12:11, 24 December 2026.)
    [GoldenFact]
    public async Task Nothing_more_is_fought_once_the_fights_are_to_be_left_not_even_what_goes_first()
    {
        Assert.NotEqual(0, await Fights(leave: false));
        Assert.Equal(0, await Fights(leave: true));

        static async Task<int> Fights(bool leave)
        {
            var f = new Fixture(GoldenGame.Install!.Data);
            f.World.Monsters.Add(Foe(1, new Point(108, 100), kind: MonsterId.FallenShaman));
            var fights = 0;
            var signal = new FightLeave();
            using var left = signal.When(() => leave || fights++ > 0);
            var picks = new Nearest();
            var clearer = new AreaClearer(f.Monsters, f.Blacklist, picks, f.Roles.Heart, f.Roles, f.Roles, RecordingBus.Over(f.Roles), f.Reporter) { Leave = signal };
            await clearer.FightNearbyAsync(20);
            return picks.Asked;
        }
    }

    [GoldenTheory]
    [InlineData(false, 0)] // an egg-layer alone, on the way through: passed by
    [InlineData(true, 2)] // with one worth fighting it is a target too
    public async Task One_that_makes_others_is_fought_first_only_while_something_is_worth_fighting(bool another, int targets)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.World.Monsters.Add(Foe(1, new Point(108, 100), kind: MonsterId.SandMaggot));
        if (another)
            f.World.Monsters.Add(Foe(2, new Point(106, 100), kind: MonsterId.SandWarrior));
        var fights = 0;
        var signal = new FightLeave();
        using var left = signal.When(() => fights++ > 0);
        var picks = new Nearest();
        var clearer = new AreaClearer(f.Monsters, f.Blacklist, picks, f.Roles.Heart, f.Roles, f.Roles, RecordingBus.Over(f.Roles), f.Reporter) { Leave = signal };
        await clearer.FightNearbyAsync(20, m => m.Class == MonsterId.SandWarrior);
        Assert.Equal(targets, picks.Most);
    }

    // (The entrance of the Chaos Sanctuary, three to ten Doom Knights immune to fire waited beside until 24 were about; run4026 21:21:20-21:22:18, 24 December 2026.)
    [GoldenTheory]
    [InlineData(3, true, false, false)]
    [InlineData(2, true, false, true)] // as many as a mercenary gets
    [InlineData(3, false, false, true)] // the monsters are what the character came for
    [InlineData(1, false, true, false)] // an altar is
    public async Task A_crowd_none_of_their_skills_hurts_is_not_waited_beside_where_a_level_is_only_crossed(int count, bool crossed, bool atAnObject, bool waited)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        for (var i = 0; i < count; i++)
        {
            f.World.Monsters.Add(Foe((uint)(i + 1), new Point(108, 100 + i), kind: MonsterId.DoomKnight));
            f.Roles.Unhurt.Add(new UnitId((uint)(i + 1)));
        }

        var clearer = new AreaClearer(f.Monsters, f.Blacklist, new Nearest(), f.Roles.Heart, f.Roles, f.Roles, RecordingBus.Over(f.Roles), f.Reporter)
        {
            Clock = f.Clock, Movement = f.Movement, Mercenary = new D2Dotnet.Automation.Town.MercenaryState { MercenaryDead = false },
            Engagement = new Engagement(ThreatAssessmentTests.Threat(Difficulty.Nightmare), f.Monsters,
                new D2Dotnet.Automation.Survival.FieldMode { Clearing = true, Passing = crossed, AtAnObject = atAnObject }, f.Roles),
        };
        var began = f.Clock.Fake.GetUtcNow();
        var fight = clearer.FightNearbyAsync(20);
        for (var i = 0; i < 2000 && !fight.IsCompleted; i++)
        {
            f.Clock.Fake.Advance(TimeSpan.FromMilliseconds(50));
            await Task.Yield();
        }

        await fight;
        Assert.Equal(waited, f.Clock.Fake.GetUtcNow() - began >= TimeSpan.FromSeconds(8));
    }

    // (Eight seconds beside one of the High Council immune to everything, the character's life 66 % to 28 %: run4228 06:39:59-06:40:08, 27 December 2026.)
    [GoldenTheory]
    [InlineData(100, false)]
    [InlineData(70, true)]
    public async Task Standing_by_for_the_mercenary_ends_as_it_costs_life(int lifeThen, bool ended)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.World.Monsters.Add(Foe(1, new Point(112, 100), kind: MonsterId.DoomKnight));
        f.Roles.Unhurt.Add(new UnitId(1));
        var clearer = new AreaClearer(f.Monsters, f.Blacklist, new Nearest(), f.Roles.Heart, f.Roles, f.Roles, RecordingBus.Over(f.Roles), f.Reporter)
        {
            Clock = f.Clock, Movement = f.Movement, Mercenary = new D2Dotnet.Automation.Town.MercenaryState { MercenaryDead = false },
        };
        void Life(int percent) =>
            f.Roles.Character = f.Roles.Character with { Stats = new StatList([new Stat(StatId.Life, percent), new Stat(StatId.MaxLife, 100), new Stat(StatId.Level, 8)]) };
        Life(100);
        f.Clock.OnWait = () =>
        {
            if (f.Clock.Waits.Count == 5)
                Life(lifeThen);
        };
        var began = f.Clock.Fake.GetUtcNow();
        await clearer.FightNearbyAsync(20);
        Assert.Equal(ended, f.Clock.Fake.GetUtcNow() - began < TimeSpan.FromSeconds(4));
        Assert.True(f.Blacklist.GivenUp(new UnitId(1)));
    }

    // (Three Scarabs 15 off, the mercenary by the character for 8 s: run4431 13:38:16-13:38:24, 29 December 2026.)
    [GoldenTheory]
    [InlineData(102, true)] // by the character
    [InlineData(112, false)] // at them already
    public async Task A_mercenary_who_stands_idle_is_brought_up_to_those_left_to_them(int mercenary, bool brought)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.World.Monsters.Add(Foe(1, new Point(115, 100), kind: MonsterId.Scarab));
        f.World.Monsters.Add(Foe(2, new Point(mercenary, 100), kind: MonsterId.Guard));
        f.Roles.Unhurt.Add(new UnitId(1));
        var clearer = new AreaClearer(f.Monsters, f.Blacklist, new Nearest(), f.Roles.Heart, f.Roles, f.Roles, RecordingBus.Over(f.Roles), f.Reporter)
        {
            Clock = f.Clock, Movement = f.Movement, Reader = f.World.Reader(GoldenGame.Install!.Data), Mercenary = new D2Dotnet.Automation.Town.MercenaryState { MercenaryDead = false },
        };
        var fight = clearer.FightNearbyAsync(20);
        for (var i = 0; i < 1000 && !fight.IsCompleted; i++)
        {
            f.Clock.Fake.Advance(TimeSpan.FromMilliseconds(50));
            await Task.Yield();
        }

        await fight;
        if (brought)
            Assert.InRange(f.Movement.Moves[0].To.DistanceTo(new Point(115, 100)), MercenaryBossFight.Close, MercenaryBossFight.Close + 2);
        else
            Assert.Empty(f.Movement.Moves);
    }

    // (Straight up to a Horadrim Ancient 22 off, and those about it seen only there: run4701 18:02:21, 2 January 2027.)
    [GoldenTheory]
    [InlineData(MonsterId.HoradrimAncient3)]
    [InlineData(MonsterId.FallenShaman)]
    public async Task To_a_raiser_far_off_the_mercenary_is_led_in_two_goes(MonsterId kind)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var them = new Point(122, 100);
        f.World.Monsters.Add(Foe(1, them, kind: kind));
        f.Roles.Unhurt.Add(new UnitId(1));
        var clearer = new AreaClearer(f.Monsters, f.Blacklist, new Nearest(), f.Roles.Heart, f.Roles, f.Roles, RecordingBus.Over(f.Roles), f.Reporter)
        {
            Clock = f.Clock, Movement = f.Movement, Mercenary = new D2Dotnet.Automation.Town.MercenaryState { MercenaryDead = false },
        };
        var fight = clearer.FightNearbyAsync(30);
        for (var i = 0; i < 1000 && !fight.IsCompleted; i++)
        {
            f.Clock.Fake.Advance(TimeSpan.FromMilliseconds(50));
            await Task.Yield();
        }

        await fight;
        Assert.InRange(f.Movement.Moves[0].To.DistanceTo(them), 11, 13);
    }

    // (Two Doom Knights side by side, and the mercenary fell to them with four potions in the bag: run4040 23:34:27, 24 December 2026.)
    [Fact]
    public void Two_side_by_side_are_gone_up_to_and_more_or_a_champion_are_not()
    {
        var (one, other, third) = (Foe(1, new Point(100, 100)), Foe(2, new Point(102, 100)), Foe(3, new Point(103, 100)));
        Assert.True(AreaClearer.MayShare([], [one]));
        Assert.True(AreaClearer.MayShare([other], [one, other]));
        Assert.False(AreaClearer.MayShare([other], [one])); // (one the mercenary is not left with)
        Assert.False(AreaClearer.MayShare([other, third], [one, other, third]));
        var champion = Foe(4, new Point(102, 100), type: MonsterType.Champion);
        Assert.False(AreaClearer.MayShare([champion], [one, champion]));
    }

    [GoldenFact]
    public async Task The_belt_is_filled_from_the_bag_while_the_mercenary_fights_alone()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.World.Monsters.Add(Foe(1, new Point(108, 100)));
        f.Roles.Unhurt.Add(new UnitId(1));
        var filled = 0;
        var bus = RecordingBus.Of((object command) => command is D2Dotnet.Automation.Survival.RefillBelt ? (object?)++filled : null);
        var clearer = new AreaClearer(f.Monsters, f.Blacklist, new Nearest(), f.Roles.Heart, f.Roles, f.Roles, bus, f.Reporter)
        {
            Clock = f.Clock, Movement = f.Movement, Mercenary = new D2Dotnet.Automation.Town.MercenaryState { MercenaryDead = false }, BeltDry = () => filled == 0,
        };
        var fight = clearer.FightNearbyAsync(20);
        for (var i = 0; i < 1000 && !fight.IsCompleted; i++)
        {
            f.Clock.Fake.Advance(TimeSpan.FromMilliseconds(50));
            await Task.Yield();
        }

        await fight;
        Assert.Equal(1, filled);
    }

    // (Mana for a whole fight spent on two Water Watcher Limbs before the High Council, run4221 05:22:17-05:22:34, 27 December 2026.)
    [GoldenTheory]
    [InlineData(MonsterId.WaterWatcherLimb, true, 0)]
    [InlineData(MonsterId.GargoyleTrap, true, 0)]
    [InlineData(MonsterId.WaterWatcherLimb, false, 1)]
    [InlineData(MonsterId.Zombie, true, 1)]
    [InlineData(MonsterId.EvilHut, true, 1)] // (it makes others)
    public async Task One_that_never_leaves_its_spot_is_passed_by_with_Teleport(MonsterId kind, bool teleports, int fought)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.Roles.Character = f.Roles.Character with
        {
            Skills = teleports ? new Dictionary<SkillId, SkillPoints> { [SkillId.Teleport] = new(1, 0, 0) }.ToFrozenDictionary() : FrozenDictionary<SkillId, SkillPoints>.Empty,
        };
        f.World.Monsters.Add(Foe(1, new Point(108, 100), kind));
        var fights = 0;
        var bus = RecordingBus.Of(command =>
        {
            if (command is not FightMonster)
                return null;
            fights++;
            f.World.Monsters.Clear();
            return true;
        });
        await new AreaClearer(f.Monsters, f.Blacklist, new Nearest(), f.Roles.Heart, f.Roles, f.Roles, bus, f.Reporter).FightNearbyAsync(20);
        Assert.Equal(fought, fights);
    }

    // (Beside a Dark Lord given up on, 76 % to 47 % and no cast: run4283 23:22:47-23:23:04, 27 December 2026.)
    [GoldenTheory]
    [InlineData(76, 1)]
    [InlineData(47, 0)]
    public async Task One_given_up_on_that_takes_life_off_the_character_is_fought_again(int before, int fought)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.Roles.Character = f.Roles.Character with { Stats = new StatList([new Stat(StatId.Life, 47 * 256), new Stat(StatId.MaxLife, 100 * 256)]) };
        f.World.Monsters.Add(Foe(1, new Point(108, 100), MonsterId.DoomKnight));
        f.Blacklist.GiveUp(new UnitId(1), TimeSpan.FromMinutes(1));
        var vitals = new D2Dotnet.Automation.Survival.VitalsHistory();
        vitals.Add(f.Clock.Fake.GetUtcNow().UtcDateTime - TimeSpan.FromSeconds(2), before);
        var fights = 0;
        var bus = RecordingBus.Of(command =>
        {
            if (command is not FightMonster)
                return null;
            fights++;
            f.World.Monsters.Clear();
            return true;
        });
        await new AreaClearer(f.Monsters, f.Blacklist, new Nearest(), f.Roles.Heart, f.Roles, f.Roles, bus, f.Reporter) { Vitals = vitals, Clock = f.Clock }.FightNearbyAsync(20);
        Assert.Equal(fought, fights);
    }

    // (A reading runs a whole beat, 7 to 13 ms: with one for each monster a pack of 35 took 0.3 to 0.4 s to choose from; run4245 10:44-10:52, 27 December 2026.)
    [GoldenFact]
    public async Task The_character_is_read_no_oftener_for_a_big_pack_than_for_a_small_one()
    {
        async Task<int> ReadsWith(int monsters)
        {
            var f = new Fixture(GoldenGame.Install!.Data);
            for (var i = 0; i < monsters; i++)
                f.World.Monsters.Add(Foe((uint)i + 1, new Point(103 + i % 8, 98 + i / 8)));
            var bus = RecordingBus.Of(command =>
            {
                if (command is not FightMonster)
                    return null;
                f.World.Monsters.Clear();
                return true;
            });
            await new AreaClearer(f.Monsters, f.Blacklist, new Nearest(), f.Roles.Heart, f.Roles, f.Roles, bus, f.Reporter).FightNearbyAsync(20, _ => true);
            return f.Roles.Reads;
        }

        Assert.Equal(await ReadsWith(2), await ReadsWith(30));
    }

    // (Called for at each Doom Knight met without them, though these are led off the seals: run4045-4049, 25 December 2026.)
    [GoldenTheory]
    [InlineData(false)]
    [InlineData(true)]
    [InlineData(false, MonsterId.TrappedSoul)] // (nor for a trapped soul in the wall, which nothing hurts: run4585 11:28:08, 31 December 2026)
    public async Task The_dead_mercenary_is_not_needed_for_immunes_that_are_led_off(bool ledOff, MonsterId who = MonsterId.Zombie)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.World.Monsters.Add(Foe(1, new Point(108, 100), kind: who));
        f.Roles.Unhurt.Add(new UnitId(1));
        var state = new D2Dotnet.Automation.Town.MercenaryState { MercenaryDead = true };
        var clearer = new AreaClearer(f.Monsters, f.Blacklist, new Nearest(), f.Roles.Heart, f.Roles, f.Roles, RecordingBus.Over(f.Roles), f.Reporter)
            { Clock = f.Clock, Movement = f.Movement, Mercenary = state, LedOffHere = () => ledOff };
        var fight = clearer.FightNearbyAsync(20);
        for (var i = 0; i < 1000 && !fight.IsCompleted; i++)
        {
            f.Clock.Fake.Advance(TimeSpan.FromMilliseconds(50));
            await Task.Yield();
        }

        await fight;
        Assert.Equal(!ledOff && who == MonsterId.Zombie, state.NeededAgainstImmunes);
    }

    // (Eight seconds beside three of them in the Plains of Despair; run3870 19:37:50, 22 December 2026.)
    [GoldenFact]
    public async Task A_trapped_soul_in_the_wall_is_not_waited_for_to_be_killed_by_the_mercenary()
    {
        Assert.True(await Waited(MonsterId.Zombie) >= TimeSpan.FromSeconds(8));
        Assert.Equal(TimeSpan.Zero, await Waited(MonsterId.TrappedSoul));
        Assert.Equal(TimeSpan.Zero, await Waited(MonsterId.Zombie, ledOff: true));
        // (Nor one behind a shut door: run4425 12:05:24, 29 December 2026.)
        Assert.Equal(TimeSpan.Zero, await Waited(MonsterId.Zombie, shut: true));
        // (Out of the character's own range and at the mercenary, one is stood by for: run4425 12:07:55, 29 December 2026.)
        Assert.Equal(TimeSpan.Zero, await Waited(MonsterId.Zombie, off: 35));
        Assert.True(await Waited(MonsterId.Zombie, off: 35, mercenary: 32) >= TimeSpan.FromSeconds(8));

        static async Task<TimeSpan> Waited(MonsterId kind, bool ledOff = false, bool shut = false, int off = 8, int? mercenary = null)
        {
            var f = new Fixture(GoldenGame.Install!.Data);
            f.World.Monsters.Add(Foe(1, new Point(100 + off, 100), kind: kind));
            if (mercenary is { } at)
                f.World.Monsters.Add(Foe(2, new Point(100 + at, 100), kind: MonsterId.Guard));
            f.Roles.Unhurt.Add(new UnitId(1));
            var clearer = new AreaClearer(f.Monsters, f.Blacklist, new Nearest(), f.Roles.Heart, f.Roles, f.Roles, RecordingBus.Over(f.Roles), f.Reporter)
                { Clock = f.Clock, Movement = f.Movement, Mercenary = new D2Dotnet.Automation.Town.MercenaryState { MercenaryDead = false }, LedOffHere = () => ledOff, ShutDoor = (_, _) => shut, Reader = f.World.Reader(GoldenGame.Install!.Data) };
            var began = f.Clock.Fake.GetUtcNow();
            var fight = clearer.FightNearbyAsync(20);
            for (var i = 0; i < 1000 && !fight.IsCompleted; i++)
            {
                f.Clock.Fake.Advance(TimeSpan.FromMilliseconds(50));
                await Task.Yield();
            }

            await fight;
            return f.Clock.Fake.GetUtcNow() - began;
        }
    }

    // ---- Fixture ----

    private static Monster Foe(uint id, Point at, MonsterId kind = MonsterId.Zombie, MonsterType type = MonsterType.Normal, int life = 100,
        IReadOnlyList<int>? mods = null) =>
        new()
        {
            Id = new UnitId(id), Class = kind, Type = type, Position = at, Mods = mods ?? [],
            Stats = new StatList([new Stat(StatId.Life, life)]),
        };

    private static Missile Fire(uint id, Point at, string name) =>
        new() { Id = new UnitId(id), Name = name, Position = at, IsGroundFire = true, Element = "fire" };

    private static Missile Bolt(uint id, Point at) =>
        new() { Id = new UnitId(id), Name = "chargedbolt", Position = at, Element = "ltng", Velocity = 20 };

    // (A Storm Caster two steps off the floor, 21 bombs thrown at the floor beside it and not one hurt it: run4515 13:08:08-13:08:19, 30 December 2026.)
    [Theory]
    [InlineData(49, true, false)] // on open ground
    [InlineData(50, true, true)] // one step in on a ledge
    [InlineData(66, true, true)]
    [InlineData(66, false, false)] // what flies on to its target
    public void What_goes_off_on_the_ground_comes_to_nothing_at_a_target_off_the_floor(int target, bool landsOnGround, bool nothing) =>
        Assert.Equal(nothing, SkillTableAttack.ComesToNothing(Walled(50, 70),
            GoldenTrait with { LandsOnGround = landsOnGround }, new Point(target, 100)));

    private static D2Dotnet.Data.SkillTrait GoldenTrait => new(SkillId.FireBlast, Element.Fire, [], false, true);

    // An open level of 200 by 200 subtiles at the world's origin.
    // (A stub of a lane, ten wide and fourteen deep, two Urdars before its mouth: run4498 06:44:16-06:44:44, 30 December 2026.)
    [Fact]
    public void The_ground_leads_on_from_a_lane_but_not_from_a_dead_end()
    {
        var cells = Enumerable.Repeat((ushort)CollisionMap.BlockPlayer, 200 * 200).ToArray();
        void Lane(int left, int right, int top, int bottom)
        {
            for (var y = top; y < bottom; y++)
                for (var x = left; x < right; x++)
                    cells[y * 200 + x] = 0;
        }

        Lane(80, 90, 60, 160);
        Lane(100, 110, 86, 100);
        Lane(80, 110, 100, 105);
        var grid = new MapGrid(new MapLevel { Id = AreaId.RiverOfFlame, Bounds = new Rect(0, 0, 40, 40), Collision = new CollisionMap(200, 200, cells) });
        var before = Foe(1, new Point(104, 103));
        Assert.False(WayOn.LeadsOn(grid, new Point(105, 88), [before]));
        Assert.True(WayOn.LeadsOn(grid, new Point(85, 90), [before]));
        Assert.False(WayOn.LeadsOn(grid, new Point(85, 90), [before, Foe(2, new Point(85, 75)), Foe(3, new Point(85, 104))]));
        Assert.True(WayOn.LeadsOn(grid, new Point(105, 88), []));
    }

    private static MapGrid Open() => Walled(0, 0);

    // The same with a wall from column from to to (exclusive), from row top to bottom (exclusive; all of them by default).
    private static MapGrid Walled(int from, int to, int top = 0, int bottom = 200)
    {
        var cells = new ushort[200 * 200];
        for (var y = top; y < bottom; y++)
            for (var x = from; x < to; x++)
                cells[y * 200 + x] = CollisionMap.BlockPlayer;
        return new MapGrid(new MapLevel { Id = AreaId.BloodMoor, Bounds = new Rect(0, 0, 40, 40), Collision = new CollisionMap(200, 200, cells) });
    }

    /// <summary>The nearest first, no table asked.</summary>
    private sealed class Nearest : ITargetSelector
    {
        public int Asked { get; private set; }

        public int Most { get; private set; }

        public Monster? Next(MainPlayer player, MapGrid grid, IReadOnlyList<Monster> candidates)
        {
            Asked++;
            Most = Math.Max(Most, candidates.Count);
            return candidates.OrderBy(m => player.Position.DistanceTo(m.Position)).FirstOrDefault();
        }
    }

    private sealed class Fixture
    {
        public Fixture(GameDatabase? data = null)
        {
            Roles = new Roles(Open());
            World = new CombatWorld(() => Roles.Character);
            var reader = World.Reader(data);
            Monsters = new MonsterQueries(reader, data ?? new GameDatabase(new NoFiles()), Roles, new Lazy<IHurtCheck>(() => Roles));
            Blacklist = new TargetBlacklist(Clock);
            Threats = new ThreatTracker(Monsters, Blacklist, Roles.Heart, Roles, Roles, Clock, RangedPositioning.MissileHalfWidth);
            Hazards = new HazardService(reader, Roles.Heart, Roles, Movement, Reporter, Clock, HazardLines) { Monsters = Monsters, HopIsDear = _ => DearHop, Portal = _ => Home, Way = () => Way };
            Positioning = new RangedPositioning(Hazards, Roles.Heart, Roles);
            Roles.OnFight = (id, _) => World.Monsters.RemoveAll(m => m.Id == id);
        }

        public FakeClock Clock { get; } = new();

        // The way the character walks at this moment.
        public IReadOnlyList<Point> Way { get; set; } = [];

        public Roles Roles { get; }

        public CombatWorld World { get; }

        public MonsterQueries Monsters { get; }

        public TargetBlacklist Blacklist { get; }

        public ThreatTracker Threats { get; }

        public bool DearHop { get; init; }

        /// <summary>Where their own portal stands; null: none.</summary>
        public Point? Home { get; init; }

        public HazardService Hazards { get; }

        public RangedPositioning Positioning { get; }

        public Escaping Movement { get; } = new();

        public TellingReporter Reporter { get; } = new();

        public ListLogger<HazardService> HazardLines { get; } = new();

        public MainPlayer Player => Roles.Character;

        // (A fight's seconds ask monstats.txt whether the monster summons: the tests that fight need the game's tables.)
        public AreaClearer Clearer(ITargetSelector selector) => new(Monsters, Blacklist, selector, Roles.Heart, Roles, Roles, RecordingBus.Over(Roles), Reporter);
    }

    /// <summary>The escapes asked of the movement, each one made.</summary>
    private sealed class Escaping : IMovement
    {
        public List<Point> Escapes { get; } = [];

        public List<MoveRequest> Moves { get; } = [];

        public Action? OnEscape { get; set; }

        public IReadOnlyList<SkillId> RequiredSkills => [SkillId.Teleport];

        public bool Can(MobilityKind kind) => true;

        public bool OnFoot { get; set; }

        public bool Can(MobilityKind kind, MoveContext context) => !OnFoot || kind != MobilityKind.Blink;

        public bool Has(MobilityKind kind) => true;

        public Task<bool> MoveToAsync(Point to, CancellationToken cancellationToken = default) => Task.FromResult(MoveTo(to));
        public Task<bool> EscapeAsync(Point to, CancellationToken cancellationToken = default) => Task.FromResult(Escape(to));
        public Task<MobilityKind?> MoveAsync(MoveRequest request, CancellationToken cancellationToken = default) => Task.FromResult(Move(request));

        public bool MoveTo(Point to) => true;

        public bool Escape(Point to)
        {
            Escapes.Add(to);
            OnEscape?.Invoke();
            return true;
        }

        public MobilityKind? Move(MoveRequest request)
        {
            Moves.Add(request);
            return MobilityKind.Walk;
        }
    }

    /// <summary>
    /// What the combat's first part asks of the roles round it: them (read through the library's heartbeat read), the grids,
    /// the act, the walk's state, the attack that cannot hurt, the fights (stage 69, step 9: was the ILegacyCombat seam's
    /// fake).
    /// </summary>
    private sealed class Roles : IPlayerGrid, IWalkState, IActMap, IHurtCheck, IMonsterFight
    {
        private readonly MapGrid _grid;

        public Roles(MapGrid grid)
        {
            _grid = grid;
            Heart = FakeGame.Heart(() =>
            {
                Reads++;
                return Character;
            });
        }

        /// <summary>How often the character was read afresh.</summary>
        public int Reads { get; private set; }

        /// <summary>Them, read afresh as the library reads them (each read is <see cref="Character"/> now).</summary>
        public HeartbeatPlayer Heart { get; }

        public MainPlayer Character { get; set; } = FakeGame.Alive(AreaId.BloodMoor) with
        {
            Position = Here, Class = CharacterClass.Sorceress,
            Stats = new StatList([new Stat(StatId.Life, 100), new Stat(StatId.MaxLife, 100), new Stat(StatId.Level, 8)]),
        };

        public HashSet<UnitId> Unhurt { get; } = [];

        public List<UnitId> CanHurtAsked { get; } = [];

        public List<(UnitId Id, int Seconds)> Fights { get; } = [];

        public Action<UnitId, int>? OnFight { get; set; }

        public MapGrid? Known { get; set; }

        public bool Retreating { get; set; }

        public bool Travelling { get; set; }

        public (Point Target, IReadOnlyList<Point>? Path)? CurrentWalk { get; set; }

        public GeneratedAct? KnownAct { get; set; }

        public GeneratedAct Act => KnownAct ?? throw new InvalidOperationException("The act's map, which this test does not hold.");

        public MapGrid GridHere() => _grid;

        public string StallFlags(Point from, Point to) => throw new NotSupportedException("No stall in the combat's tests.");

        public MapGrid? KnownGrid => Known;

        public bool CanHurt(MainPlayer player, Monster monster)
        {
            CanHurtAsked.Add(monster.Id);
            return !Unhurt.Contains(monster.Id);
        }

        public Task FightAsync(UnitId id, int seconds, CancellationToken cancellationToken = default)
        {
            Fight(id, seconds);
            return Task.CompletedTask;
        }

        public void Fight(UnitId id, int seconds)
        {
            Fights.Add((id, seconds));
            OnFight?.Invoke(id, seconds);
        }
    }

    /// <summary>The monsters and missiles in sight, and them.</summary>
    private sealed class CombatWorld(Func<MainPlayer> player) : IGameReadSource
    {
        public List<Monster> Monsters { get; } = [];

        public List<Missile> Missiles { get; } = [];

        public List<Monster> Corpses { get; } = [];

        public GameReader Reader(GameDatabase? data) =>
            new(new GameProcess(new NoMemory()), data ?? new GameDatabase(new NoFiles()), default(GameOffsets)) { Source = this };

        public T Read<T>(string read) => (T)(read switch
        {
            "Save" => null,
            "MainPlayer" => player(),
            "Monsters" => (object)Monsters.ToList(),
            // (Nearest first, as the game's read gives them.)
            "Missiles" => Missiles.OrderBy(m => m.Position.DistanceTo(player().Position)).ToList(),
            "Corpses" => Corpses.ToList(),
            "IsInGame" or "PlayerInWorld" => true,
            _ => throw new InvalidOperationException($"A read of {read}, which this fake does not hold."),
        })!;
    }

    private sealed class NoFiles : IGameFileProvider
    {
        public bool Exists(string path) => false;

        public byte[]? ReadFile(string path) => null;

        public IEnumerable<string> EnumerateFiles(string directory) => [];
    }

    private sealed class NoMemory : IProcessMemory
    {
        public uint ProcessId => 0;

        public nuint ModuleBaseAddress => 0;

        public uint ModuleSize => 0;

        public bool TryRead(nuint address, Span<byte> buffer) => throw new InvalidOperationException($"A read of the process at {address:X}.");

        public void Dispose()
        {
        }
    }
}
