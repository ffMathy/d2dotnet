using System.Collections.Frozen;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Automation.Tests.Movement;
using D2Dotnet.Automation.Tests.Navigation;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;

namespace D2Dotnet.Automation.Tests.Combat;

/// <summary>
/// Stage 36 of the architecture's migration: the rest of the old fight loop (the SampleBot's LegacyFightTail) split into its
/// rules, each checked as the old loop had it (the same limits, spots, lines and counts): <see cref="PressingAttacker"/>,
/// <see cref="DoorOnLine"/>, <see cref="LineOfSight"/>, <see cref="Approach"/>, <see cref="Kite"/>,
/// <see cref="ArmsLengthAttacker"/>, <see cref="ClearLine"/>, <see cref="NoDamageReposition"/>,
/// <see cref="CasterMeleeGiveUp"/> and <see cref="AttackTarget"/>; the class's attack (<see cref="SkillTableAttack"/> with
/// <see cref="SorceressMeteorTactics"/>, ClassCombat moved) and the boss fight (<see cref="BossFighter"/> with
/// <see cref="PlainBossTactic"/> and <see cref="PortalFirstBossTactic"/>, Boss.Fight moved).
/// </summary>
public sealed partial class FightEngineTests
{
    // ---- The order ----

    [Fact]
    public void The_split_rules_follow_the_first_ones_in_the_old_loop_s_order()
    {
        var f = new Fixture();
        var attack = new KeptAttack();
        var doors = Doors(f);
        IFightTactic[] rest =
        [
            new PressingAttacker(f.Monsters, attack, f.Clock),
            new DoorOnLine(f.Reader, doors),
            new LineOfSight(f.Monsters, Positioning(f), f.Movement, f.Reporter, 18),
            new Approach(f.Monsters, f.Roles.Heart, f.Fight, f.Movement, f.Reporter, 18),
            new Kite(f.Monsters, f.Hazards, new FlinchWatch(f.Clock.Time), f.Movement, f.Roles, f.Reporter, f.Clock),
            new ArmsLengthAttacker(f.Monsters, attack, f.Clock),
            new ClearLine(f.Monsters, Positioning(f), attack, f.Fight, f.Reporter, f.Clock),
            new NoDamageReposition(f.Monsters, f.Fight, f.Reporter, f.Clock),
            new CasterMeleeGiveUp(f.Monsters, attack, f.Roles),
            new AttackTarget(attack, f.Reporter, f.Clock),
        ];
        Assert.Equal([900, 1000, 1100, 1200, 1300, 1350, 1400, 1500, 1600, 1700], rest.Select(t => t.Order));
        // (After AvoidRetaliation, the last of stage 35's.)
        Assert.All(rest, t => Assert.True(t.Order > new AvoidRetaliation(f.Monsters, f.Fight, f.Reporter).Order));
        var engine = f.Engine(rest.Reverse());
        Assert.Equal(rest.Select(t => t.GetType()), engine.Tactics.Select(t => t.GetType()));
    }

    // ---- PressingAttacker, ArmsLengthAttacker, AttackTarget ----

    [Fact]
    public async Task One_at_arm_s_length_while_the_target_is_further_is_hit_first()
    {
        var f = new Fixture();
        var attack = new KeptAttack();
        var tactic = new PressingAttacker(f.Monsters, attack, f.Clock);
        var target = Foe(1, new Point(110, 100), life: Monster.FullLife);
        f.World.Monsters.AddRange([target, Foe(2, new Point(102, 100), life: Monster.FullLife)]);
        var context = f.Context(target);
        f.Clock.Fake.Advance(TimeSpan.FromMilliseconds(300));
        Assert.Equal(TacticResult.Handled, (await tactic.TryAsync(context)));
        Assert.Equal(["attack 2"], attack.Attacks);
        Assert.Equal(1, context.Session.Attacks);
        Assert.Equal(300, context.Session.FirstCast);
        // (With the character's traps at work on a target in reach the step back's turn comes instead: run4100 16:14:39, 25 December 2026.)
        var trapper = new PressingAttacker(f.Monsters, attack, f.Clock) { TrapsWork = (_, _) => true };
        Assert.Equal(TacticResult.Pass, await trapper.TryAsync(f.Context(target)));
        Assert.Equal(TacticResult.Handled, await trapper.TryAsync(f.Context(target, reach: 5)));
        // (Of several the one hurt most, not the nearest: seven of the High Council, twelve casts and none dead, run4358 16:10:39, 28 December 2026.)
        var several = new KeptAttack();
        f.World.Monsters.Add(Foe(3, new Point(103, 100), life: Monster.FullLife * 2 / 5));
        Assert.Equal(TacticResult.Handled, await new PressingAttacker(f.Monsters, several, f.Clock).TryAsync(f.Context(target)));
        // With no traps by the one beside them, it becomes the target, so that they are laid by it; once, then it is hit all the same.
        // (Nine seconds of Fire Blast at a Zealot at arm's length and not a trap laid; run4455 20:13:32, 29 December 2026.)
        var assassin = Profiles.Generic(CharacterClass.Assassin);
        var layer = new PressingAttacker(f.Monsters, new KeptAttack(), f.Clock)
            { TrapsWork = (_, _) => false, Profiles = new CharacterProfileProvider([assassin with { Style = assassin.Style with { Kind = CombatKind.Trapper } }]) };
        f.Roles.Character = f.Roles.Character with { Class = CharacterClass.Assassin };
        var handing = f.Context(target);
        Assert.Equal(TacticResult.End("another in range"), await layer.TryAsync(handing));
        Assert.NotNull(handing.Session.Another);
        Assert.Equal(TacticResult.Handled, await layer.TryAsync(handing));
        // (Not to one the traps do nothing to: eight Storm Casters hurt in turn and one of them dead, run4515 13:58:07, 30 December 2026.)
        var inVain = new PressingAttacker(f.Monsters, new KeptAttack(), f.Clock) { TrapsWork = (_, _) => false, TrapsHurt = (_, _) => false, Profiles = layer.Profiles };
        Assert.Equal(TacticResult.Handled, await inVain.TryAsync(f.Context(target)));
        Assert.Equal(["attack 3"], several.Attacks);
        f.World.Monsters.RemoveAll(m => m.Id == new UnitId(3));
        attack.Attacks.Remove("attack 2");
        // (Nor with nothing for the one beside them but what cools down or falls later: run4210 02:59:12, 27 December 2026.)
        Assert.Equal(TacticResult.Pass, await new PressingAttacker(f.Monsters, attack, f.Clock) { ComesTooLate = (_, m) => m.Id == new UnitId(2) }.TryAsync(f.Context(target)));
        // An immune one beside them is not; the target itself beside them is the attack's, later.
        f.Roles.Unhurt.Add(new UnitId(2));
        Assert.Equal(TacticResult.Pass, (await tactic.TryAsync(f.Context(target))));
        f.Roles.Unhurt.Clear();
        Assert.Equal(TacticResult.Pass, (await tactic.TryAsync(f.Context(Foe(2, new Point(102, 100))))));
    }

    // (A Storm Caster left at 22 % for a fresh one that had come up; run4515 13:58:28, 30 December 2026.)
    [Theory]
    [InlineData(22, 96, 20, false)] // finished first
    [InlineData(60, 96, 20, true)] // hardly more hurt
    [InlineData(22, 96, 5, true)] // out of reach
    public async Task One_much_nearer_its_end_is_finished_before_a_fresh_one_at_arm_s_length(int target, int beside, int reach, bool turned)
    {
        var f = new Fixture();
        var attack = new KeptAttack();
        f.World.Monsters.AddRange([Foe(1, new Point(110, 100), life: Monster.FullLife * target / 100), Foe(2, new Point(102, 100), life: Monster.FullLife * beside / 100)]);
        var context = f.Context(f.World.Monsters[0], reach: reach);
        Assert.Equal(turned ? TacticResult.Handled : TacticResult.Pass, await new PressingAttacker(f.Monsters, attack, f.Clock).TryAsync(context));
        Assert.Equal(turned ? TacticResult.Handled : TacticResult.Pass, await new ArmsLengthAttacker(f.Monsters, attack, f.Clock).TryAsync(context));
        Assert.Equal(turned ? ["attack 2", "attack 2"] : [], attack.Attacks);
    }

    // (Four Soul Killers round the character, each given up in turn at a third of its life: run4453 19:27:24, 29 December 2026.)
    [Theory]
    [InlineData(80, 60, 30, 3)] // the one hurt most, not the first read
    [InlineData(20, 60, 30, 0)] // the target itself: its own attack's
    [InlineData(30, 60, 30, 0)] // as hurt as the other: no change of mind
    public async Task Of_those_at_arm_s_length_the_one_hurt_most_is_hit_until_it_is_dead(int target, int first, int second, int hit)
    {
        var f = new Fixture();
        var attack = new KeptAttack();
        Monster At(uint id, int x, int y, int percent) => Foe(id, new Point(x, y), life: Monster.FullLife * percent / 100);
        f.World.Monsters.AddRange([At(1, 102, 100, target), At(2, 101, 101, first), At(3, 100, 102, second)]);
        Assert.Equal(hit > 0 ? TacticResult.Handled : TacticResult.Pass, await new ArmsLengthAttacker(f.Monsters, attack, f.Clock).TryAsync(f.Context(f.World.Monsters[0])));
        Assert.Equal(hit > 0 ? [$"attack {hit}"] : [], attack.Attacks);
    }

    // (Shot dead at 2 paces, 270 life each: run4084 11:22:30, 25 December 2026.)
    [GoldenFact]
    public async Task One_that_blows_up_is_not_shot_at_arm_s_length_while_the_target_is_further()
    {
        var f = new Fixture();
        var attack = new KeptAttack();
        var monsters = new D2Dotnet.Automation.World.MonsterQueries(f.Reader, GoldenGame.Install!.Data, f.Roles, new Lazy<D2Dotnet.Automation.World.IHurtCheck>(() => f.Roles));
        var tactic = new PressingAttacker(monsters, attack, f.Clock);
        var target = Foe(1, new Point(110, 100), kind: MonsterId.UndeadStygianDoll);
        var beside = Foe(2, new Point(102, 100), kind: MonsterId.UndeadStygianDoll);
        f.World.Monsters.AddRange([target, beside]);
        Assert.Equal(TacticResult.Pass, await tactic.TryAsync(f.Context(target)));
        Assert.Empty(attack.Attacks);
        // Running up: every shot is for them, no buff before.
        Assert.False(monsters.BlastRunsUp(f.Roles.Character));
        f.World.Monsters[0] = target with { Mode = 15 };
        Assert.True(monsters.BlastRunsUp(f.Roles.Character));
        f.World.Monsters[0] = Foe(1, new Point(110, 100), kind: MonsterId.Zombie) with { Mode = 15 };
        Assert.False(monsters.BlastRunsUp(f.Roles.Character));
    }

    // (Waited for and walked up to, every Doll died beside them: run4133 01:53:19-01:53:40, 26 December 2026.)
    [GoldenFact]
    public async Task Hammers_are_in_the_air_while_those_that_blow_up_run_up()
    {
        var f = new Fixture();
        var phase = Profiles.Hammerdin.Phases[^1];
        var attack = new KeptAttack();
        var monsters = new D2Dotnet.Automation.World.MonsterQueries(f.Reader, GoldenGame.Install!.Data, f.Roles, new Lazy<D2Dotnet.Automation.World.IHurtCheck>(() => f.Roles));
        var tactic = new PressingAttacker(monsters, attack, f.Clock)
        {
            Profiles = new CharacterProfileProvider([Profiles.WarCryBarb with { Class = f.Roles.Heart.Player().Class, Style = phase.Style, Skills = phase.Skills }]),
        };
        var at = f.Roles.Character.Position;
        var doll = Foe(1, new Point(at.X + 18, at.Y), kind: MonsterId.UndeadStygianDoll);
        f.World.Monsters.Add(doll);
        Assert.Equal(TacticResult.Pass, await tactic.TryAsync(f.Context(doll))); // (standing still: nothing to meet)
        f.World.Monsters[0] = doll with { Mode = 15 };
        Assert.Equal(TacticResult.Handled, await tactic.TryAsync(f.Context(doll)));
        f.World.Monsters[0] = Foe(1, doll.Position, kind: MonsterId.Zombie) with { Mode = 15 };
        Assert.Equal(TacticResult.Pass, await tactic.TryAsync(f.Context(f.World.Monsters[0])));
        Assert.Equal(["attack 1"], attack.Attacks);
    }

    // (29 hammers past the one beside them, a Horadrim Ancient further off the target: run3960 22:55:13, 23 December 2026.)
    [Fact]
    public async Task The_fight_turns_to_one_beside_them_the_hammers_would_pass_by_and_again_after_an_attack_at_it()
    {
        var f = new Fixture();
        var phase = Profiles.Hammerdin.Phases[^1];
        var hammers = new CharacterProfileProvider([Profiles.WarCryBarb with { Class = f.Roles.Heart.Player().Class, Style = phase.Style, Skills = phase.Skills }]);
        var attack = new KeptAttack();
        var tactic = new PressingAttacker(f.Monsters, attack, f.Clock) { Profiles = hammers };
        var (x, y) = (f.Roles.Character.Position.X, f.Roles.Character.Position.Y);
        var target = Foe(1, new Point(x + 10, y));
        f.World.Monsters.AddRange([target, Foe(2, new Point(x + 2, y))]);
        var context = f.Context(target);
        Assert.Equal(TacticVerdict.End, (await tactic.TryAsync(context)).Verdict);
        Assert.Equal(new UnitId(2), context.Session.Another?.Id);
        Assert.Empty(attack.Attacks);
        Assert.Equal(TacticResult.Handled, await tactic.TryAsync(context));
        Assert.Equal(["attack 2"], attack.Attacks);
        // (The sword swung at a Devilkin beside them for 5 s, no step round it: run4630 22:57:52, 1 January 2027.)
        Assert.Equal(TacticVerdict.End, (await tactic.TryAsync(context)).Verdict);
        Assert.Equal(["attack 2"], attack.Attacks);
    }

    // (Five to seven Dark Archers in sight, a wall beside them and not a hammer that came to one: run4631 23:18:37, 23:21:56, 23:23:13, 1 January 2027.)
    [Theory]
    [InlineData(true, 3, false, true)]
    [InlineData(false, 3, false, false)] // in the open already
    [InlineData(true, 2, false, false)] // no pack
    [InlineData(true, 3, true, false)] // shut in by them: no way but through one
    public async Task One_whose_hammers_a_wall_ends_steps_into_the_open_with_a_pack_in_sight(bool wall, int pack, bool shutIn, bool steps)
    {
        var f = new Fixture();
        var phase = Profiles.Hammerdin.Phases[^1];
        var hammers = new CharacterProfileProvider([Profiles.WarCryBarb with { Class = f.Roles.Heart.Player().Class, Style = phase.Style, Skills = phase.Skills }]);
        var (x, y) = (f.Roles.Character.Position.X, f.Roles.Character.Position.Y);
        var cells = new ushort[200 * 200];
        for (var row = 0; wall && row < 200; row++)
            cells[row * 200 + x - 1] = CollisionMap.BlockPlayer | CollisionMap.MissileBarrier;
        var grid = new MapGrid(new MapLevel { Id = AreaId.BloodMoor, Bounds = new Rect(0, 0, 40, 40), Collision = new CollisionMap(200, 200, cells) });
        f.World.Monsters.AddRange(Enumerable.Range(0, pack).Select(i => Foe((uint)(i + 1), new Point(x + 8, y + 2 * i))));
        if (shutIn)
            f.World.Monsters.AddRange(Enumerable.Range(-2, 5).Select(i => Foe((uint)(i + 20), new Point(x + 1, y + i))));
        var context = new FightContext(f.Context(f.World.Monsters[0]).Session, f.Roles.Character, f.World.Monsters[0], () => grid);
        var tactic = new OutOfTheCorner(f.Monsters, f.Movement, f.Roles.Heart, f.Clock, f.Reporter, hammers);
        Assert.Equal(steps ? TacticResult.Handled : TacticResult.Pass, await tactic.TryAsync(context));
        if (!steps)
            return;
        Assert.True(HammerPositioning.IsOpen(context.Session.BlockedSpots.Single(), grid));
        // (Only twice a fight, and for no other build.)
        await tactic.TryAsync(context);
        Assert.Equal(TacticResult.Pass, await tactic.TryAsync(context));
        Assert.Equal(TacticResult.Pass, await new OutOfTheCorner(f.Monsters, f.Movement, f.Roles.Heart, f.Clock, f.Reporter, CharacterProfileProvider.Default)
            .TryAsync(new FightContext(f.Context(f.World.Monsters[0]).Session, f.Roles.Character, f.World.Monsters[0], () => grid)));
    }

    // (A tunnel of the Maggot Lair, 31 about and no hammer thrown for two and a half minutes: run4635 00:21:16, 2 January 2027.)
    [Theory]
    [InlineData(25, true)] // a room behind them
    [InlineData(60, false)] // none so near
    public async Task In_a_tunnel_a_hammer_thrower_goes_back_to_open_ground_for_the_pack_to_follow(int room, bool goes)
    {
        var f = new Fixture();
        var phase = Profiles.Hammerdin.Phases[^1];
        var hammers = new CharacterProfileProvider([Profiles.WarCryBarb with { Class = f.Roles.Heart.Player().Class, Style = phase.Style, Skills = phase.Skills }]);
        var (x, y) = (f.Roles.Character.Position.X, f.Roles.Character.Position.Y);
        var cells = new ushort[200 * 200];
        for (var at = 0; at < cells.Length; at++)
            if (at % 200 > x - room && (at / 200 < y - 1 || at / 200 > y + 2))
                cells[at] = CollisionMap.BlockPlayer | CollisionMap.MissileBarrier;
        var grid = new MapGrid(new MapLevel { Id = AreaId.BloodMoor, Bounds = new Rect(0, 0, 40, 40), Collision = new CollisionMap(200, 200, cells) });
        f.World.Monsters.AddRange(Enumerable.Range(0, 4).Select(i => Foe((uint)(i + 1), new Point(x + 4 + 2 * i, y))));
        var context = new FightContext(f.Context(f.World.Monsters[0]).Session, f.Roles.Character, f.World.Monsters[0], () => grid);
        var tactic = new OutOfTheCorner(f.Monsters, f.Movement, f.Roles.Heart, f.Clock, f.Reporter, hammers);
        Assert.Equal(goes ? TacticResult.Handled : TacticResult.Pass, await tactic.TryAsync(context));
        if (goes)
        {
            // In the room, or at its mouth where who comes out of the tunnel walks into the hammers.
            var spot = context.Session.BlockedSpots.Single();
            Assert.True(spot.X <= x - room && (HammerPositioning.IsOpen(spot, grid, 4) || Enumerable.Range(0, 4).Any(row => HammerPositioning.Passes(spot, new Point(x - room, y - 1 + row), grid))),
                $"{spot.X - x + room},{spot.Y - y}");
        }
    }

    // (A unique Sand Maggot's brood ten deep to the east, and the tunnel behind them 45 long due north, no corner near enough; run4642 01:58:20, 2 January 2027.)
    [Theory]
    [InlineData(1, 1, true)] // who follows north comes from the south, where a hammer's first step goes
    [InlineData(1.5, 2.2, true)]
    [InlineData(0.5, 1, true)]
    [InlineData(1, 4, false)] // they stop too far off for it
    public void Back_into_a_tunnel_due_north_the_hammers_meet_whoever_comes_up_to_the_character(double within, double body, bool goes)
    {
        var cells = new ushort[200 * 200];
        for (var at = 0; at < cells.Length; at++)
        {
            var (x, y) = (at % 200, at / 200);
            if (!(x is >= 100 and <= 103 && y <= 103 || x >= 100 && y is >= 100 and <= 103))
                cells[at] = CollisionMap.BlockPlayer | CollisionMap.MissileBarrier;
        }

        var grid = new MapGrid(new MapLevel { Id = AreaId.BloodMoor, Bounds = new Rect(0, 0, 40, 40), Collision = new CollisionMap(200, 200, cells) });
        var way = HammerPositioning.WayWhereTheyFollow(new Point(104, 102), grid, 40, 4, [.. Enumerable.Range(0, 5).Select(i => new Point(107 + 2 * i, 101))], _ => false, within, body);
        Assert.Equal(goes, way is not null);
        if (way is null)
            return;
        var place = way[^1];
        Assert.True(place.X is >= 100 and <= 103 && place.Y < 100, $"{place}");
        Assert.True(way.Count <= 15, $"{way.Count} steps");
        Assert.Null(HammerPositioning.WayWhereTheyFollow(new Point(104, 102), grid, 40, 4, [new Point(107, 101)], _ => false));
    }

    // (A Sand Warrior in the way back, fought from within the walk, which stepped back again: fifteen fights deep, 75 s without a hammer; run4639 01:28:29, 2 January 2027.)
    [Fact]
    public async Task A_fight_on_the_way_back_through_a_tunnel_takes_no_step_back_of_its_own()
    {
        var f = new Fixture();
        var phase = Profiles.Hammerdin.Phases[^1];
        var hammers = new CharacterProfileProvider([Profiles.WarCryBarb with { Class = f.Roles.Heart.Player().Class, Style = phase.Style, Skills = phase.Skills }]);
        var (x, y) = (f.Roles.Character.Position.X, f.Roles.Character.Position.Y);
        var cells = new ushort[200 * 200];
        for (var at = 0; at < cells.Length; at++)
            if (at % 200 > x - 12 && (at / 200 < y - 1 || at / 200 > y + 2))
                cells[at] = CollisionMap.BlockPlayer | CollisionMap.MissileBarrier;
        var grid = new MapGrid(new MapLevel { Id = AreaId.BloodMoor, Bounds = new Rect(0, 0, 40, 40), Collision = new CollisionMap(200, 200, cells) });
        f.World.Monsters.AddRange(Enumerable.Range(0, 4).Select(i => Foe((uint)(i + 1), new Point(x + 4 + 2 * i, y))));
        FightContext Fight() => new(f.Context(f.World.Monsters[0]).Session, f.Roles.Character, f.World.Monsters[0], () => grid);
        var tactic = new OutOfTheCorner(f.Monsters, f.Movement, f.Roles.Heart, f.Clock, f.Reporter, hammers);
        TacticResult? within = null;
        f.Movement.OnTheWay = async () => within = await tactic.TryAsync(Fight());
        Assert.Equal(TacticResult.Handled, await tactic.TryAsync(Fight()));
        Assert.Equal(TacticResult.Pass, within);
        Assert.Single(f.Movement.Moves);
    }

    // (Another tunnel of it, no room within 40 steps, but a corner 11 steps back: 50 s and no hammer thrown; run4636 00:47:13, 2 January 2027.)
    [Theory]
    [InlineData(true, 4, 4, 0, true)] // it leads on to the south: who follows comes from the north, on the hammers' way
    [InlineData(false, 4, 4, 0, false)] // it ends there
    [InlineData(true, 8, 4, 0, false)] // none of them is upon the character yet: they would not follow
    [InlineData(true, 4, 1, 0, false)] // one alone is stepped round first
    [InlineData(true, 4, 1, 1, true)] // and drawn back once a step brought no hammer to it
    [InlineData(true, 2, 2, 0, true)] // two with no room to stand round them: drawn back at once; run4639 01:27:56
    public async Task In_a_tunnel_without_a_room_a_hammer_thrower_goes_round_the_corner_where_the_pack_walks_into_the_hammers(bool southward, int off, int foes, int steps, bool goes)
    {
        var f = new Fixture();
        var phase = Profiles.Hammerdin.Phases[^1];
        var hammers = new CharacterProfileProvider([Profiles.WarCryBarb with { Class = f.Roles.Heart.Player().Class, Style = phase.Style, Skills = phase.Skills }]);
        var (x, y) = (f.Roles.Character.Position.X, f.Roles.Character.Position.Y);
        var cells = new ushort[200 * 200];
        for (var at = 0; at < cells.Length; at++)
        {
            var (cx, cy) = (at % 200, at / 200);
            var along = cy >= y - 1 && cy <= y + 2 && cx >= x - 13;
            var down = southward && cx >= x - 13 && cx <= x - 10 && cy >= y - 1;
            if (!along && !down)
                cells[at] = CollisionMap.BlockPlayer | CollisionMap.MissileBarrier;
        }

        var grid = new MapGrid(new MapLevel { Id = AreaId.BloodMoor, Bounds = new Rect(0, 0, 40, 40), Collision = new CollisionMap(200, 200, cells) });
        f.World.Monsters.AddRange(Enumerable.Range(0, foes).Select(i => Foe((uint)(i + 1), new Point(x + off + 2 * i, y))));
        var context = new FightContext(f.Context(f.World.Monsters[0]).Session, f.Roles.Character, f.World.Monsters[0], () => grid);
        context.Session.MovesWithoutAttack = steps;
        var tactic = new OutOfTheCorner(f.Monsters, f.Movement, f.Roles.Heart, f.Clock, f.Reporter, hammers);
        Assert.Equal(goes ? TacticResult.Handled : TacticResult.Pass, await tactic.TryAsync(context));
        if (!goes)
            return;
        var spot = context.Session.BlockedSpots.Single();
        Assert.True(spot.X <= x - 10 && spot.Y > y + 2, $"{spot.X - x},{spot.Y - y}");
        Assert.True(HammerPositioning.Passes(spot, new Point(spot.X, spot.Y - 3), grid));
        // Nobody came after them: not back from there again in the next fight, till a while later.
        var next = new FightContext(f.Context(f.World.Monsters[0]).Session, f.Roles.Character, f.World.Monsters[0], () => grid);
        next.Session.MovesWithoutAttack = steps;
        Assert.Equal(TacticResult.Pass, await tactic.TryAsync(next));
    }

    // (Two seconds without a hammer in the midst of Pindleskin's pack, 28 % of their life taken meanwhile; run4667 11:12:34-11:12:36, 2 January 2027.)
    [Fact]
    public async Task Struck_while_waiting_for_the_pack_to_follow_the_character_waits_no_longer()
    {
        var f = new Fixture();
        var phase = Profiles.Hammerdin.Phases[^1];
        var hammers = new CharacterProfileProvider([Profiles.WarCryBarb with { Class = f.Roles.Heart.Player().Class, Style = phase.Style, Skills = phase.Skills }]);
        var (x, y) = (f.Roles.Character.Position.X, f.Roles.Character.Position.Y);
        var cells = new ushort[200 * 200];
        for (var at = 0; at < cells.Length; at++)
        {
            var (cx, cy) = (at % 200, at / 200);
            if (!(cy >= y - 1 && cy <= y + 2 && cx >= x - 13) && !(cx >= x - 13 && cx <= x - 10 && cy >= y - 1))
                cells[at] = CollisionMap.BlockPlayer | CollisionMap.MissileBarrier;
        }

        var grid = new MapGrid(new MapLevel { Id = AreaId.BloodMoor, Bounds = new Rect(0, 0, 40, 40), Collision = new CollisionMap(200, 200, cells) });
        f.World.Monsters.AddRange(Enumerable.Range(0, 4).Select(i => Foe((uint)(i + 1), new Point(x + 4 + 2 * i, y))));
        f.Roles.Character = f.Roles.Character with { Stats = new StatList([new Stat(StatId.Life, 100), new Stat(StatId.MaxLife, 100)]) };
        f.Clock.OnWait = () =>
        {
            if (f.Clock.Waits[^1] == "OutOfTheCorner.TheyFollow")
                f.Roles.Character = f.Roles.Character with { Stats = new StatList([new Stat(StatId.Life, 72), new Stat(StatId.MaxLife, 100)]) };
        };
        var context = new FightContext(f.Context(f.World.Monsters[0]).Session, f.Roles.Character, f.World.Monsters[0], () => grid);
        f.Movement.OnTheWay = () =>
        {
            f.Roles.Character = f.Roles.Character with { Position = context.Session.BlockedSpots.Single() };
            return Task.CompletedTask;
        };
        var began = f.Clock.Fake.GetUtcNow();
        Assert.Equal(TacticResult.Handled, await new OutOfTheCorner(f.Monsters, f.Movement, f.Roles.Heart, f.Clock, f.Reporter, hammers).TryAsync(context));
        Assert.Contains("OutOfTheCorner.TheyFollow", f.Clock.Waits);
        Assert.InRange((f.Clock.Fake.GetUtcNow() - began).TotalMilliseconds, 1, 200);
    }

    // (Ten Venom Lords about them, 5.3 s of steps for a shot at one and not a hammer thrown: run3965 00:02:50, 24 December 2026.)
    [Fact]
    public async Task With_several_on_the_hammers_way_they_are_thrown_from_there_whoever_the_target_is()
    {
        var f = new Fixture();
        var phase = Profiles.Hammerdin.Phases[^1];
        var hammers = new CharacterProfileProvider([Profiles.WarCryBarb with { Class = f.Roles.Heart.Player().Class, Style = phase.Style, Skills = phase.Skills }]);
        var attack = new KeptAttack();
        var tactic = new PressingAttacker(f.Monsters, attack, f.Clock) { Profiles = hammers };
        var (x, y) = (f.Roles.Character.Position.X, f.Roles.Character.Position.Y);
        var target = Foe(1, new Point(x + 5, y + 5));
        f.World.Monsters.AddRange([target, Foe(2, new Point(x - 2, y)), Foe(3, new Point(x + 3, y - 3)), Foe(4, new Point(x + 1, y + 3))]);
        Assert.Equal(TacticResult.Handled, await tactic.TryAsync(f.Context(target)));
        Assert.Equal(["attack 2"], attack.Attacks);
    }

    // (The High Council round them, and steps toward Toorc Icefist in place of hammers: run4132 01:37:43, 26 December 2026.)
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task In_a_crowd_one_on_the_hammers_way_is_enough_to_throw_them_from_there(bool crowd)
    {
        var f = new Fixture();
        var phase = Profiles.Hammerdin.Phases[^1];
        var hammers = new CharacterProfileProvider([Profiles.WarCryBarb with { Class = f.Roles.Heart.Player().Class, Style = phase.Style, Skills = phase.Skills }]);
        var attack = new KeptAttack();
        var tactic = new PressingAttacker(f.Monsters, attack, f.Clock) { Profiles = hammers };
        var (x, y) = (f.Roles.Character.Position.X, f.Roles.Character.Position.Y);
        var target = Foe(1, new Point(x + 5, y + 5));
        f.World.Monsters.AddRange([target, Foe(2, new Point(x + 2, y - 4)), Foe(3, new Point(x + 4, y + 1))]);
        if (crowd)
            f.World.Monsters.Add(Foe(4, new Point(x + 1, y + 4)));
        Assert.Equal(crowd ? TacticResult.Handled : TacticResult.Pass, await tactic.TryAsync(f.Context(target)));
        Assert.Equal(crowd ? ["attack 2"] : [], attack.Attacks);
    }

    // (Two of four at 5.1, and the one on the hammers' way stepped round: run4141 03:23:53, 26 December 2026.)
    [Fact]
    public async Task Those_a_little_beyond_the_hammers_first_turn_count_to_the_crowd()
    {
        var f = new Fixture();
        var phase = Profiles.Hammerdin.Phases[^1];
        var hammers = new CharacterProfileProvider([Profiles.WarCryBarb with { Class = f.Roles.Heart.Player().Class, Style = phase.Style, Skills = phase.Skills }]);
        var attack = new KeptAttack();
        var tactic = new PressingAttacker(f.Monsters, attack, f.Clock) { Profiles = hammers };
        var (x, y) = (f.Roles.Character.Position.X, f.Roles.Character.Position.Y);
        var target = Foe(1, new Point(x + 5, y - 1));
        f.World.Monsters.AddRange([target, Foe(2, new Point(x, y + 2)), Foe(3, new Point(x + 5, y + 1)), Foe(4, new Point(x + 1, y))]);
        Assert.Equal(TacticResult.Handled, await tactic.TryAsync(f.Context(target)));
        Assert.Equal(["attack 2"], attack.Attacks);
    }

    // (Four Maulers beside them, 3 s of steps and stuns and not a hammer thrown: run4138 02:35:01, 26 December 2026.)
    [Theory]
    [InlineData(3, 1, 1, 3)] // round them, none on the hammers' first turn
    [InlineData(10, 1, 2, 3)] // walking up
    [InlineData(10, 1, 1, 0)] // standing off
    [InlineData(17, 1, 2, 0)] // too far off yet
    public async Task A_pack_round_them_or_walking_up_is_met_with_hammers_before_any_step(int off, int apart, int mode, int thrown)
    {
        var f = new Fixture();
        var phase = Profiles.Hammerdin.Phases[^1];
        var hammers = new CharacterProfileProvider([Profiles.WarCryBarb with { Class = f.Roles.Heart.Player().Class, Style = phase.Style, Skills = phase.Skills }]);
        var attack = new KeptAttack();
        var tactic = new PressingAttacker(f.Monsters, attack, f.Clock) { Profiles = hammers };
        var (x, y) = (f.Roles.Character.Position.X, f.Roles.Character.Position.Y);
        f.World.Monsters.AddRange([.. Enumerable.Range(0, 3).Select(i => Foe((uint)(i + 1), new Point(x + off, y + 1 + i * apart)) with { Mode = (uint)mode })]);
        var context = f.Context(f.World.Monsters[0]);
        for (var i = 0; i < thrown; i++)
            Assert.Equal(TacticResult.Handled, await tactic.TryAsync(context));
        // Then the step for one of them, as ever.
        var after = attack.Attacks.Count;
        await tactic.TryAsync(context);
        Assert.Equal((thrown, thrown), (after, attack.Attacks.Count));
    }

    [Theory]
    [InlineData(1, 0)] // standing: only the wider turns would meet them, and those end on the walls
    [InlineData(2, 1)] // walking up
    public async Task In_a_small_chamber_hammers_are_thrown_ahead_only_at_those_who_walk_up(int mode, int thrown)
    {
        var f = new Fixture();
        var phase = Profiles.Hammerdin.Phases[^1];
        var hammers = new CharacterProfileProvider([Profiles.WarCryBarb with { Class = f.Roles.Heart.Player().Class, Style = phase.Style, Skills = phase.Skills }]);
        var attack = new KeptAttack();
        var tactic = new PressingAttacker(f.Monsters, attack, f.Clock) { Profiles = hammers };
        var (x, y) = (f.Roles.Character.Position.X, f.Roles.Character.Position.Y);
        var cells = new ushort[200 * 200];
        for (var at = 0; at < cells.Length; at++)
            if (Math.Abs(at % 200 - x) > 5 || Math.Abs(at / 200 - y) > 5)
                cells[at] = CollisionMap.BlockPlayer | CollisionMap.MissileBarrier;
        var grid = new MapGrid(new MapLevel { Id = AreaId.BloodMoor, Bounds = new Rect(0, 0, 40, 40), Collision = new CollisionMap(200, 200, cells) });
        f.World.Monsters.AddRange([.. Enumerable.Range(0, 3).Select(i => Foe((uint)(i + 1), new Point(x + 4, y + 1 + i)) with { Mode = (uint)mode })]);
        await tactic.TryAsync(new FightContext(f.Context(f.World.Monsters[0]).Session, f.Roles.Character, f.World.Monsters[0], () => grid));
        Assert.Equal(thrown, attack.Attacks.Count);
    }

    // (Two walks, at them and then round them, and not a hammer thrown at a Diablo of 16 %: run3966 00:25:29, 24 December 2026.)
    [Fact]
    public async Task One_who_stands_just_so_is_not_walked_at_the_target_first_when_it_is_near()
    {
        var f = new Fixture();
        var phase = Profiles.Hammerdin.Phases[^1];
        var hammers = new CharacterProfileProvider([Profiles.WarCryBarb with { Class = f.Roles.Heart.Player().Class, Style = phase.Style, Skills = phase.Skills }]);
        var tactic = new Approach(f.Monsters, f.Roles.Heart, f.Fight, f.Movement, f.Reporter, 18) { Profiles = hammers };
        var at = f.Roles.Character.Position;
        var near = Foe(1, new Point(at.X + 8, at.Y));
        var far = Foe(2, new Point(at.X + 16, at.Y));
        f.World.Monsters.AddRange([near, far]);
        Assert.Equal(TacticResult.Pass, await tactic.TryAsync(f.Context(near, reach: 4)));
        Assert.NotEqual(TacticResult.Pass, await tactic.TryAsync(f.Context(far, reach: 4)));
    }

    // (Radament 22 off, a Burning Dead by the way to them, "no shot": run4014 18:34:01, 24 December 2026.)
    [GoldenTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task One_the_way_to_leads_into_a_crowd_is_shot_at_from_afar_when_the_shot_flies_that_far(bool shot)
    {
        var f = new Fixture();
        f.Movement.Blink = false;
        var shots = new CastReach(CharacterProfileProvider.Default, () => GoldenGame.Install!.Data.SkillTraits, () => new KeptAttack());
        var tactic = new Approach(f.Monsters, f.Roles.Heart, f.Fight, f.Movement, f.Reporter, 18) { Shots = shot ? shots : null };
        var at = f.Roles.Character.Position;
        var target = Foe(1, new Point(at.X + 22, at.Y));
        // (Beside the way, not on the line of the shot; out of their range of 5 here.)
        f.World.Monsters.AddRange([target, Foe(2, new Point(at.X + 6, at.Y + 3)), Foe(3, new Point(at.X + 7, at.Y - 3))]);
        Assert.Equal(shot ? TacticResult.Pass : TacticResult.End("no shot"), await tactic.TryAsync(f.Context(target, reach: 5)));
    }

    // (The Ancients, held by the mercenary and the bear for 20 s, not one Tornado cast at them: run4090 12:53:07-12:53:27, 25 December 2026.)
    [Theory]
    [InlineData(7, 100, true, true)]
    [InlineData(7, 40, true, false)] // hurt: not walked in to
    [InlineData(7, 100, false, false)] // nobody holds them
    [InlineData(15, 100, true, false)] // cast from afar: no need to go in
    public async Task Those_a_companion_holds_are_walked_up_to_by_one_who_casts_from_close_by(int reach, int life, bool held, bool walks)
    {
        var f = new Fixture();
        f.Movement.Blink = false;
        f.Roles.Character = f.Roles.Character with { Stats = new StatList([new Stat(StatId.Life, life), new Stat(StatId.MaxLife, 100)]) };
        var at = f.Roles.Character.Position;
        var target = Foe(1, new Point(at.X + 22, at.Y), MonsterId.AncientBarbarian3, MonsterType.SuperUnique);
        f.World.Monsters.AddRange([target, Foe(2, new Point(at.X + 22, at.Y + 3), MonsterId.AncientBarbarian, MonsterType.SuperUnique),
            Foe(3, new Point(at.X + 20, at.Y - 2), MonsterId.AncientBarbarian2, MonsterType.SuperUnique)]);
        if (held)
            f.World.Monsters.Add(Foe(4, new Point(at.X + 19, at.Y), MonsterId.DruBear));
        var tactic = new Approach(f.Monsters, f.Roles.Heart, f.Fight, f.Movement, f.Reporter, 18);
        for (var i = 0; i < 2 && f.Fight.Walks.Count == 0; i++)
        {
            f.Roles.Character = f.Roles.Character with { Position = new Point(at.X + 7, at.Y) };
            await tactic.TryAsync(f.Context(target, reach: reach));
        }

        Assert.Equal(walks, f.Fight.Walks.Count > 0);
    }

    // (What Blood Raven raises, not walked into 60 times with never under 89 % life: run4312 05:28:46-05:29:36, 28 December 2026.)
    [Theory]
    [InlineData(7, 95, 95, MonsterType.Normal, true)]
    [InlineData(7, 85, 100, MonsterType.Normal, false)] // 15 % lost in the last seconds
    [InlineData(7, 70, 70, MonsterType.Normal, false)] // not well
    [InlineData(7, 95, 95, MonsterType.Champion, false)]
    [InlineData(15, 95, 95, MonsterType.Normal, false)] // cast from afar: no need to go in
    public async Task One_who_casts_from_close_by_walks_in_among_ordinary_ones_while_they_take_little(int reach, int life, int before, MonsterType others, bool walks)
    {
        var f = new Fixture();
        f.Movement.Blink = false;
        f.Roles.Character = f.Roles.Character with { Stats = new StatList([new Stat(StatId.Life, life), new Stat(StatId.MaxLife, 100)]) };
        var vitals = new D2Dotnet.Automation.Survival.VitalsHistory();
        vitals.Add(f.Now.AddSeconds(-1), before);
        var at = f.Roles.Character.Position;
        var target = Foe(1, new Point(at.X + 22, at.Y), MonsterId.BloodRaven, MonsterType.Unique);
        f.World.Monsters.AddRange([target, Foe(2, new Point(at.X + 18, at.Y + 3), type: others), Foe(3, new Point(at.X + 17, at.Y - 2), type: others)]);
        var tactic = new Approach(f.Monsters, f.Roles.Heart, f.Fight, f.Movement, f.Reporter, 18) { Vitals = vitals, Clock = f.Clock };
        for (var i = 0; i < 2 && f.Fight.Walks.Count == 0; i++)
        {
            f.Roles.Character = f.Roles.Character with { Position = new Point(at.X + 7, at.Y) };
            await tactic.TryAsync(f.Context(target, reach: reach));
        }

        Assert.Equal(walks, f.Fight.Walks.Count > 0);
    }

    // (Stormtree's pack killed the mercenary while the character kept back at 97 % life: run4346 13:11:54-13:12:06, 28 December 2026.)
    [Theory]
    [InlineData(7, 97, 97, true, true)]
    [InlineData(10, 97, 97, true, true)] // any skill cast from close by
    [InlineData(7, 97, 97, false, false)] // nobody holds any of them
    [InlineData(7, 84, 100, true, false)] // they take a lot
    [InlineData(15, 97, 97, true, false)] // cast from afar
    public async Task One_who_casts_from_close_by_walks_in_beside_the_companion_who_holds_most_of_a_champion_s_pack(int reach, int life, int before, bool held, bool walks)
    {
        var f = new Fixture();
        f.Movement.Blink = false;
        f.Roles.Character = f.Roles.Character with { Stats = new StatList([new Stat(StatId.Life, life), new Stat(StatId.MaxLife, 100)]) };
        var vitals = new D2Dotnet.Automation.Survival.VitalsHistory();
        vitals.Add(f.Now.AddSeconds(-1), before);
        var at = f.Roles.Character.Position;
        var target = Foe(1, new Point(at.X + 22, at.Y), MonsterId.BloodRaven, MonsterType.Unique);
        f.World.Monsters.AddRange([target, Foe(2, new Point(at.X + 18, at.Y + 3), type: MonsterType.Champion), Foe(3, new Point(at.X + 17, at.Y - 2), type: MonsterType.Champion)]);
        if (held)
            f.World.Monsters.Add(Foe(4, new Point(at.X + 19, at.Y + 4), MonsterId.DruBear)); // (beside one of the two)
        var tactic = new Approach(f.Monsters, f.Roles.Heart, f.Fight, f.Movement, f.Reporter, 18) { Vitals = vitals, Clock = f.Clock };
        for (var i = 0; i < 2 && f.Fight.Walks.Count == 0; i++)
        {
            f.Roles.Character = f.Roles.Character with { Position = new Point(at.X + 7, at.Y) };
            await tactic.TryAsync(f.Context(target, reach: reach));
        }

        Assert.Equal(walks, f.Fight.Walks.Count > 0);
    }

    // (One Undead Soul Killer 4 off took 701 of 1,646 life at once: run4346 13:23:21, 28 December 2026.)
    [GoldenTheory]
    [InlineData(MonsterId.UndeadSoulKiller, true, false)]
    [InlineData(MonsterId.UndeadSoulKiller, false, false)]
    [InlineData(MonsterId.Thrasher, true, true)]
    [InlineData(MonsterId.Thrasher, false, true)] // ordinary ones, taking little
    public void Nobody_walks_in_among_those_that_blow_up_as_they_die(MonsterId kind, bool held, bool goes)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.Roles.Character = f.Roles.Character with { Stats = new StatList([new Stat(StatId.Life, 97), new Stat(StatId.MaxLife, 100)]) };
        var at = f.Roles.Character.Position;
        IReadOnlyList<Monster> others = [Foe(2, new Point(at.X + 9, at.Y + 5), kind), Foe(3, new Point(at.X + 9, at.Y - 5), kind)];
        f.World.Monsters.AddRange(others);
        if (held)
            f.World.Monsters.Add(Foe(4, new Point(at.X + 10, at.Y + 6), MonsterId.DruBear)); // (beside one of the two)
        var vitals = new D2Dotnet.Automation.Survival.VitalsHistory();
        Assert.Equal(goes, Approach.GoesIn(f.Roles.Character, 7, others, f.Monsters, vitals, f.Now));
        Assert.Equal(goes && held, Approach.FightsBeside(f.Roles.Character, 7, others, f.Monsters, vitals, f.Now));
    }

    [Theory]
    [InlineData(7, 97, true, false)]
    [InlineData(10, 97, true, false)]
    [InlineData(10, 97, false, true)] // nobody holds them
    [InlineData(7, 97, false, false)] // nor does the skill reach from where the step ends
    [InlineData(7, 62, false, false)]
    [InlineData(7, 55, true, true)] // not well
    [InlineData(7, 55, false, true)]
    [InlineData(15, 97, true, true)] // cast from afar
    public async Task On_foot_one_who_casts_from_close_by_does_not_step_back_from_those_a_companion_holds(int reach, int life, bool held, bool steps)
    {
        var f = new Fixture();
        f.Movement.Blink = false;
        f.Roles.Character = f.Roles.Character with { Stats = new StatList([new Stat(StatId.Life, life), new Stat(StatId.MaxLife, 100)]) };
        var kite = new Kite(f.Monsters, f.Hazards, new FlinchWatch(f.Clock.Time), f.Movement, f.Roles, f.Reporter, f.Clock) { Vitals = new D2Dotnet.Automation.Survival.VitalsHistory() };
        var at = f.Roles.Character.Position;
        var target = Foe(1, new Point(at.X + 2, at.Y));
        f.World.Monsters.AddRange([target, Foe(2, new Point(at.X + 2, at.Y + 2))]);
        if (held)
            f.World.Monsters.Add(Foe(3, new Point(at.X + 3, at.Y + 1), MonsterId.DruBear));
        await kite.TryAsync(f.Context(target, reach: reach));
        Assert.Equal(steps, f.Movement.Moves.Count > 0);
    }

    // (The High Council let come for 26 s with three Tornados cast: run4081 11:02:58-11:03:20, 25 December 2026.)
    [GoldenTheory]
    [InlineData(80, true)]
    [InlineData(20, false)]
    public async Task One_on_its_way_is_shot_at_meanwhile_when_the_shot_flies_that_far_and_the_mana_is_there(int mana, bool shot)
    {
        var f = new Fixture();
        f.Roles.Character = f.Roles.Character with { Stats = new StatList([new Stat(StatId.Mana, mana), new Stat(StatId.MaxMana, 100)]) };
        var shots = new CastReach(CharacterProfileProvider.Default, () => GoldenGame.Install!.Data.SkillTraits, () => new KeptAttack());
        var motion = new MonsterMotionTracker(f.Clock.Time);
        var tactic = new Approach(f.Monsters, f.Roles.Heart, f.Fight, f.Movement, f.Reporter, 18) { Motion = motion, Clock = f.Clock, Shots = shots };
        var at = f.Roles.Character.Position;
        motion.Read([Foe(1, new Point(at.X + 24, at.Y))]);
        f.Clock.Fake.Advance(TimeSpan.FromMilliseconds(600));
        var target = Foe(1, new Point(at.X + 15, at.Y));
        motion.Read([target]);
        Assert.Equal(shot ? TacticResult.Pass : TacticResult.Handled, await tactic.TryAsync(f.Context(target, reach: 8)));
        Assert.Empty(f.Fight.Walks);
    }

    // (Diablo's Bone Prison: run3877 22:03:18, 22 December 2026.)
    [Fact]
    public async Task Shut_in_by_a_bone_prison_its_nearest_piece_is_broken_and_none_of_it_is_an_enemy()
    {
        var f = new Fixture();
        var attack = new KeptAttack { StopsAtFirst = true };
        f.Movement.Blink = false;
        var tactic = new BreakOut(f.Monsters, attack, f.Movement, f.Reporter, f.Clock);
        var target = Foe(1, new Point(110, 100), MonsterId.Diablo, MonsterType.Unique);
        f.World.Monsters.AddRange(
        [
            target, Foe(2, new Point(102, 100), MonsterId.BonePrison), Foe(3, new Point(98, 100), MonsterId.BonePrison2),
            Foe(4, new Point(100, 101), MonsterId.BonePrison3), Foe(5, new Point(100, 98), MonsterId.BonePrison4),
        ]);
        Assert.Equal(["Diablo"], f.Monsters.Enemies(Here, 40).Select(m => m.Class.ToString()));
        Assert.Empty(PlainBossTactic.GuardsToFight(Here, target, f.World.Monsters, _ => false));
        Assert.Equal(TacticResult.Handled, await tactic.TryAsync(f.Context(target)));
        Assert.Equal(["attack 4"], attack.Attacks);
        // What lands over the bars goes at the boss itself. (Diablo at 3 %, run3879.)
        var over = new KeptAttack();
        Assert.Equal(TacticResult.Handled, await new BreakOut(f.Monsters, over, f.Movement, f.Reporter, f.Clock).TryAsync(f.Context(target)));
        Assert.Equal(["attack 1"], over.Attacks);
        // A way out between the bars first of all, once a prison; then the boss again.
        var opened = 0;
        var ready = new BreakOut(f.Monsters, over, f.Movement, f.Reporter, f.Clock) { WayOut = _ => Task.FromResult(++opened == 1) };
        Assert.Equal(TacticResult.Handled, await ready.TryAsync(f.Context(target)));
        Assert.Equal((1, 1), (opened, over.Attacks.Count));
        Assert.Equal(TacticResult.Handled, await ready.TryAsync(f.Context(target)));
        Assert.Equal((1, 2), (opened, over.Attacks.Count));
        // One who can teleport is out without breaking anything.
        f.Movement.Blink = true;
        Assert.Equal(TacticResult.Pass, await tactic.TryAsync(f.Context(target)));
        f.Movement.Blink = false;
        // One piece broken: out between the others.
        f.World.Monsters.RemoveAll(m => m.Class == MonsterId.BonePrison3);
        Assert.Equal(TacticResult.Pass, await tactic.TryAsync(f.Context(target)));
    }

    // (Back in a prison through the portal between its bars; run4183 17:47:48, 26 December 2026.)
    [Theory]
    [InlineData(100, 100, true)]
    [InlineData(101, 100, true)] // (by one side of it, the other 4 off)
    [InlineData(100, 101, true)]
    [InlineData(103, 100, false)] // (outside, all four within 6)
    [InlineData(100, 103, false)]
    public void Whoever_stands_between_the_four_pieces_of_a_prison_is_shut_in_and_whoever_stands_beside_it_is_not(int x, int y, bool shutIn)
    {
        var f = new Fixture();
        f.World.Monsters.AddRange(
        [
            Foe(2, new Point(102, 100), MonsterId.BonePrison), Foe(3, new Point(97, 100), MonsterId.BonePrison2),
            Foe(4, new Point(100, 102), MonsterId.BonePrison3), Foe(5, new Point(100, 97), MonsterId.BonePrison4),
        ]);
        Assert.Equal(shutIn, f.Monsters.CagedBy(new Point(x, y)) is not null);
    }

    [Fact]
    public async Task After_no_step_back_one_at_arm_s_length_is_hit_and_else_the_target()
    {
        var f = new Fixture();
        var attack = new KeptAttack();
        var target = Foe(1, new Point(102, 100), life: Monster.FullLife);
        // (The other hurt more: as hurt as the target, the fight stays with the target.)
        f.World.Monsters.AddRange([target, Foe(2, new Point(100, 102))]);
        Assert.Equal(TacticResult.Handled, (await new ArmsLengthAttacker(f.Monsters, attack, f.Clock).TryAsync(f.Context(target))));
        Assert.Equal(["attack 2"], attack.Attacks);
        f.World.Monsters.RemoveAt(1);
        Assert.Equal(TacticResult.Pass, (await new ArmsLengthAttacker(f.Monsters, attack, f.Clock).TryAsync(f.Context(target))));
        var context = f.Context(target);
        context.Session.MovesWithoutAttack = 3;
        Assert.Equal(TacticResult.Handled, (await new AttackTarget(attack, f.Reporter, f.Clock).TryAsync(context)));
        Assert.Equal(["attack 2", "attack 1"], attack.Attacks);
        Assert.Equal((1, 1, 0), (context.Session.Attacks, context.Session.CastsWithoutDamage, context.Session.MovesWithoutAttack));
        Assert.Contains("attacking the Zombie", f.Reporter.Told);
    }

    // ---- DoorOnLine, LineOfSight ----

    [Fact]
    public async Task A_closed_door_on_the_line_is_opened_and_one_that_did_not_open_blocks_the_line()
    {
        var f = new Fixture();
        var navigation = new FakeNavigation();
        var doors = Doors(f, navigation);
        var tactic = new DoorOnLine(f.Reader, doors);
        var target = Foe(1, new Point(110, 100));
        var context = f.Context(target);
        Assert.Equal(TacticResult.Pass, (await tactic.TryAsync(context)));
        Assert.Null(context.ClosedDoor);
        var door = new GameObject { Id = new UnitId(50), Class = ObjectId.DoorCathedralLeft, Position = new Point(105, 101), IsSelectable = true };
        f.World.Objects.Add(door);
        context = f.Context(target);
        Assert.Equal(TacticResult.Handled, (await tactic.TryAsync(context)));
        Assert.Same(door, context.ClosedDoor);
        Assert.NotEmpty(navigation.Calls);
        // One that would not open is not tried again: the tick passes on, the door kept for the line's rule, which
        // counts the line blocked by it and moves for a shot.
        navigation.OnUseObject = (_, _) => false;
        await tactic.TryAsync(f.Context(target));
        context = f.Context(target);
        Assert.Equal(TacticResult.Pass, (await tactic.TryAsync(context)));
        Assert.Same(door, context.ClosedDoor);
        Assert.Equal(TacticResult.Handled, (await new LineOfSight(f.Monsters, Positioning(f), f.Movement, f.Reporter, 18).TryAsync(context)));
        Assert.Equal(1, context.Session.MovesWithoutAttack);
    }

    [Fact]
    public async Task What_stands_behind_a_door_being_opened_is_left_alone_until_it_is_open()
    {
        var f = new Fixture();
        var navigation = new FakeNavigation();
        var doors = Doors(f, navigation);
        var (behind, beside) = (Foe(1, new Point(110, 100)), Foe(2, new Point(95, 100)));
        f.World.Monsters.AddRange([behind, beside]);
        f.World.Objects.Add(new GameObject { Id = new UnitId(50), Class = ObjectId.DoorCathedralLeft, Position = new Point(105, 101), IsSelectable = true });
        var blacklist = new D2Dotnet.Automation.World.TargetBlacklist(f.Clock) { ShutOff = doors.IsShutOff };
        (bool Behind, bool Beside)? meanwhile = null;
        navigation.OnUseObject = (_, _) =>
        {
            meanwhile = (blacklist.GivenUp(behind.Id), blacklist.GivenUp(beside.Id));
            return true;
        };
        Assert.Equal(TacticResult.Handled, await new DoorOnLine(f.Reader, doors).TryAsync(f.Context(behind)));
        Assert.Equal((true, false), meanwhile);
        Assert.False(blacklist.GivenUp(behind.Id));
    }

    [Fact]
    public void A_door_beside_their_counts_once_their_moves_got_no_shot()
    {
        var f = new Fixture();
        var tactic = new DoorOnLine(f.Reader, Doors(f));
        f.World.Objects.Add(new GameObject { Id = new UnitId(50), Class = ObjectId.DoorCathedralLeft, Position = new Point(97, 104), IsSelectable = true });
        var context = f.Context(Foe(1, new Point(110, 100)));
        Assert.Null(tactic.Find(context));
        context.Session.MovesWithoutAttack = 1;
        Assert.NotNull(tactic.Find(context));
    }

    [Fact]
    public async Task A_wall_between_them_is_walked_round_for_a_clear_shot_and_never_into_a_crowd()
    {
        // A wall at x 105 from y 97 to 103, between them (100, 100) and the target (110, 100).
        var f = new Fixture(grid: Walled(Enumerable.Range(97, 7).Select(y => new Point(105, y))));
        var tactic = new LineOfSight(f.Monsters, Positioning(f), f.Movement, f.Reporter, 18);
        var target = Foe(1, new Point(110, 100));
        f.World.Monsters.Add(target);
        var context = f.Context(target);
        Assert.Equal(TacticResult.Handled, (await tactic.TryAsync(context)));
        Assert.Equal(1, context.Session.MovesWithoutAttack);
        var move = Assert.Single(f.Movement.Moves);
        Assert.True(move.OnFootFirst && move.Quick == true && move.Straight == true);
        Assert.Contains("to a clear shot at the Zombie", f.Reporter.Told);
        // A clear line: not this rule's tick.
        Assert.Equal(TacticResult.Pass, (await new LineOfSight(f.Monsters, Positioning(f), f.Movement, f.Reporter, 18).TryAsync(new Fixture().Context(target))));
        // Past four moves without a cast, round the wall towards it, unless where the way leads is crowded.
        context.Session.MovesWithoutAttack = 4;
        f.World.Monsters.AddRange([Foe(2, new Point(106, 106)), Foe(3, new Point(107, 106))]);
        var crowded = await tactic.TryAsync(context);
        Assert.Contains(crowded, new[] { TacticResult.End("no shot"), TacticResult.Handled });
    }

    // (Three Rock Worms round a corner, 30 s of traps at each for nothing; run4436 14:31:57-14:33:27, 29 December 2026.)
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)] // immune to the traps: the Fire Blast wants a clear line; run4457 20:44:18
    public async Task A_trapper_stays_behind_a_wall_their_traps_see_past_until_those_do_nothing(bool inVain, bool immune, bool walks)
    {
        var f = new Fixture(grid: Walled(Enumerable.Range(97, 7).Select(y => new Point(105, y))));
        f.Roles.Character = f.Roles.Character with { Class = CharacterClass.Assassin, Skills = new Dictionary<SkillId, SkillPoints> { [SkillId.LightningSentry] = new(20, 0, 0) } };
        var profiles = new CharacterProfileProvider([Profiles.Trapsin]);
        var target = Foe(1, new Point(110, 100));
        f.World.Monsters.Add(target);
        var tactic = new LineOfSight(f.Monsters, Positioning(f), f.Movement, f.Reporter, 18)
            { Shots = new CastReach(profiles, () => throw new InvalidOperationException("No table is read here."), () => null) { TrapsSee = _ => 25, TrapDoesNothing = (_, _, _) => immune } };
        var context = f.Context(target);
        context.Session.TrapsInVain = (100, default, inVain);
        Assert.Equal(walks ? TacticResult.Handled : TacticResult.Pass, await tactic.TryAsync(context));
    }

    // (Three guards killed at the character's feet in Nihlathak's sight, and 67 % of their life gone with one of the bodies; run4669 11:29:19, 2 January 2027.)
    [GoldenTheory]
    [InlineData(MonsterId.Nihlathak, 28, 3, true)]
    [InlineData(MonsterId.Nihlathak, 8, 3, false)] // at hand: struck
    [InlineData(MonsterId.Nihlathak, 28, 1, false)]
    [InlineData(MonsterId.Andariel, 28, 3, false)]
    public async Task One_who_fights_at_arm_s_length_leads_the_guards_out_of_sight_of_who_blows_up_the_dead(MonsterId boss, int off, int guards, bool back)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var phase = Profiles.Hammerdin.Phases[^1];
        var hammers = new CharacterProfileProvider([Profiles.WarCryBarb with { Class = f.Roles.Heart.Player().Class, Style = phase.Style, Skills = phase.Skills }]);
        var at = f.Roles.Character.Position;
        var lord = Foe(9, new Point(at.X + off, at.Y), kind: boss, type: MonsterType.SuperUnique);
        f.World.Monsters.Add(lord);
        f.World.Monsters.AddRange(Enumerable.Range(0, guards).Select(i => Foe((uint)(i + 1), new Point(at.X + 4, at.Y + i))));
        var grid = new MapGrid(new MapLevel { Id = AreaId.HallsOfVaught, Bounds = new Rect(0, 0, 40, 40), Collision = new CollisionMap(200, 200, new ushort[200 * 200]) });
        var context = new FightContext(f.Context(f.World.Monsters[1]).Session, f.Roles.Character, f.World.Monsters[1], () => grid);
        var (to, asked) = (default(Point), false);
        f.Movement.OnTheWay = () =>
        {
            (to, asked) = (new Point(at.X + off - AwayFromTheCorpseBlower.Clear, at.Y), true);
            f.Roles.Character = f.Roles.Character with { Position = to };
            return Task.CompletedTask;
        };
        var tactic = new AwayFromTheCorpseBlower(f.Monsters, f.Movement, f.Roles.Heart, f.Clock, hammers, new D2Dotnet.Automation.Steps.Routines.StepScope(f.Reporter));
        Assert.Equal(back, tactic.CanLead(f.Roles.Character, grid));
        Assert.Equal(back ? TacticResult.Handled : TacticResult.Pass, await tactic.TryAsync(context));
        Assert.Equal(back, asked);
        if (back)
            Assert.Equal(TacticResult.Pass, await tactic.TryAsync(new FightContext(context.Session, f.Roles.Character, context.Target, () => grid))); // (out of its sight: they are fought here)
    }

    // (Nihlathak walked closer to among the bodies of their guards, one of which took 57 % of Kessra's life; run4525 17:07:47, 30 December 2026.)
    [GoldenTheory]
    [InlineData(MonsterId.Nihlathak, 25, false)]
    [InlineData(MonsterId.Nihlathak, 5, true)] // the traps do not see so far
    [InlineData(MonsterId.Zombie, 25, true)]
    public async Task A_trapper_does_not_walk_closer_to_one_that_blows_up_corpses(MonsterId kind, int sees, bool walks)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.Roles.Character = f.Roles.Character with { Class = CharacterClass.Assassin, Skills = new Dictionary<SkillId, SkillPoints> { [SkillId.LightningSentry] = new(20, 0, 0) } };
        var profiles = new CharacterProfileProvider([Profiles.Trapsin]);
        var target = Foe(1, new Point(126, 100), kind: kind);
        f.World.Monsters.Add(target);
        var tactic = new Approach(f.Monsters, f.Roles.Heart, f.Fight, f.Movement, f.Reporter, 18)
            { Profiles = profiles, Shots = new CastReach(profiles, () => throw new InvalidOperationException("No table is read here."), () => null) { TrapsSee = _ => sees } };
        f.Movement.Blink = false;
        Assert.Equal(!walks, await tactic.TryAsync(f.Context(target)) == TacticResult.Pass);
        Assert.Equal(walks, f.Fight.Walks.Count > 0);
    }

    [Fact]
    public void Traps_that_see_a_target_and_take_nothing_from_it_for_four_seconds_are_in_vain_until_it_loses_life()
    {
        var start = new DateTime(2026, 12, 29, 14, 32, 0, DateTimeKind.Utc);
        var traps = TrapPlacement.InVain(null, 100, true, start);
        Assert.False(TrapPlacement.InVain(traps, 100, true, start.AddSeconds(3)).TooLong);
        Assert.True(TrapPlacement.InVain(traps, 100, true, start.AddSeconds(4)).TooLong);
        Assert.False(TrapPlacement.InVain(traps, 100, false, start.AddSeconds(4)).TooLong); // none that sees it yet
        Assert.False(TrapPlacement.InVain(traps, 99, true, start.AddSeconds(4)).TooLong);
        Assert.False(TrapPlacement.InVain((100, start, true), 80, true, start.AddSeconds(9)).TooLong);
    }

    // (A Wraith in the Jail's wall: four traps laid anew every second in the place of the four before, for 12 s; run4437 14:51:25, 29 December 2026.)
    [Theory]
    [InlineData(4, 0, 4, true)]
    [InlineData(4, 1, 3, false)] // one short there: laid
    [InlineData(4, 1, 4, true)]
    [InlineData(2, 3, 2, false)] // most of them see it
    [InlineData(0, 5, 0, false)]
    public void Traps_by_the_spot_that_see_nothing_of_the_target_are_not_laid_again(int missing, int seeing, int blind, bool noMore)
    {
        var spot = new Point(100, 100);
        var seen = Enumerable.Range(1, seeing).Select(i => Foe((uint)i, new Point(110, 100))).ToList();
        var traps = seen.Concat(Enumerable.Range(20, blind).Select(i => Foe((uint)i, new Point(103, 100)))).ToList();
        Assert.Equal(noMore, TrapPlacement.Blind(missing, seeing, 5, spot, traps, seen));
        Assert.False(TrapPlacement.Blind(missing, seeing, 5, new Point(80, 100), traps, seen)); // laid elsewhere
    }

    // (Five traps in a doorway of the Tower Cellar for nothing; run4440 16:06:10, 29 December 2026.)
    [Fact]
    public void Traps_that_take_nothing_are_laid_anew_apart_from_where_they_stand()
    {
        var (character, target) = (new Point(100, 100), new Point(111, 100));
        var before = TrapPlacement.Spot(character, target, Walled([]))!.Value;
        var at = TrapPlacement.Elsewhere(character, target, Walled([]), 15, 25, [before])!.Value;
        Assert.InRange(at.DistanceTo(before), TrapPlacement.ElsewhereBy, 20);
        Assert.InRange(at.DistanceTo(target), TrapPlacement.FromTarget, 10);
        Assert.InRange(at.DistanceTo(character), 0, 15);
        // A wall one step past the target, and one on each side of the lane: nowhere else to lay them.
        var lane = Enumerable.Range(90, 40).SelectMany(x => new[] { new Point(x, 98), new Point(x, 102) }).Concat(Enumerable.Range(98, 5).Select(y => new Point(112, y)));
        Assert.Null(TrapPlacement.Elsewhere(character, target, Walled(lane), 15, 25, [before, new Point(102, 100)]));
    }

    // (30 runs round rocks for one cast; run4247, 27 December 2026.)
    [Theory]
    [InlineData(20, false, false)]
    [InlineData(20, true, true)]
    [InlineData(2, false, true)]
    public async Task A_long_way_to_a_clear_shot_is_hopped_unless_a_hop_is_dear(int wall, bool dear, bool onFootFirst)
    {
        var f = new Fixture(grid: Walled(Enumerable.Range(100 - wall, (2 * wall) + 1).Select(y => new Point(105, y))));
        var target = Foe(1, new Point(110, 100));
        f.World.Monsters.Add(target);
        var tactic = new LineOfSight(f.Monsters, Positioning(f), f.Movement, f.Reporter, 18) { HopIsDear = _ => dear };
        Assert.Equal(TacticResult.Handled, await tactic.TryAsync(f.Context(target)));
        Assert.Equal(onFootFirst, Assert.Single(f.Movement.Moves).OnFootFirst);
    }

    // (Eighteen steps round a wall, 2 off one Infel with four more by it: 86 % to 43 % of the character's life; run4250 12:09:25, 27 December 2026.)
    [Fact]
    public async Task The_hop_round_a_wall_lands_clear_of_every_monster()
    {
        var f = new Fixture(grid: Walled(Enumerable.Range(80, 41).Select(y => new Point(105, y))));
        var target = Foe(1, new Point(110, 100));
        List<Point> ends = [new(106, 74), new(106, 126)];
        f.World.Monsters.AddRange([target, Foe(2, ends[0]), Foe(3, ends[1])]);
        var tactic = new LineOfSight(f.Monsters, Positioning(f), f.Movement, f.Reporter, 18);
        Assert.Equal(TacticResult.Handled, await tactic.TryAsync(f.Context(target)));
        var hop = Assert.Single(f.Movement.Moves).CastTo;
        Assert.NotNull(hop);
        Assert.NotEqual(default(Point), hop.Value);
        Assert.All(ends, e => Assert.True(hop.Value.DistanceTo(e) > LineOfSight.ClearOfThem, $"{hop} by {e}"));
    }

    // (4 s stood for an Oblivion Knight that walked away; run3873, 22 December 2026.)
    [Theory]
    [InlineData(false, 5)]
    [InlineData(true, 20)]
    public async Task A_crowd_round_the_wall_is_waited_for_only_while_it_comes_nearer(bool comes, int waits)
    {
        var f = new Fixture(grid: Walled(Enumerable.Range(80, 61).Select(y => new Point(105, y))));
        var tactic = new LineOfSight(f.Monsters, Positioning(f), f.Movement, f.Reporter, 18) { Clock = f.Clock };
        var target = Foe(1, new Point(108, 100));
        // (Two where the way round leads.)
        f.World.Monsters.AddRange([target, Foe(2, new Point(102, 92)), Foe(3, new Point(103, 92))]);
        var context = f.Context(target);
        context.Session.MovesWithoutAttack = 4;
        TacticResult result;
        while ((result = await tactic.TryAsync(context)) == TacticResult.Handled)
        {
            if (comes)
                target = target with { Position = new Point(108, target.Position.Y - 1) }; // (along the way round, by the wall's nearer end)
            context = new FightContext(context.Session, f.Roles.Character, target, f.Roles.GridHere) { Reach = context.Reach };
        }

        Assert.Equal(TacticResult.End("no shot"), result);
        Assert.Equal(waits, f.Clock.Waits.Count(w => w == "LineOfSight.WaitRound"));
        Assert.Empty(f.Movement.Moves);

        // The next of the same crowd is not waited for all over again: none came just now.
        if (comes)
            return;
        var next = f.Context(Foe(4, target.Position));
        next.Session.MovesWithoutAttack = 4;
        Assert.Equal(TacticResult.End("no shot"), await tactic.TryAsync(next));
        Assert.Equal(waits, f.Clock.Waits.Count(w => w == "LineOfSight.WaitRound"));
    }

    // (Fifteen Doom Knights let come round for a shot at one Oblivion Knight: run4060 04:33:30, 25 December 2026.)
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_crowd_the_character_cannot_hurt_is_not_let_come_round_the_wall(bool hurt)
    {
        var f = new Fixture(grid: Walled(Enumerable.Range(80, 61).Select(y => new Point(105, y))));
        var tactic = new LineOfSight(f.Monsters, Positioning(f), f.Movement, f.Reporter, 18) { Clock = f.Clock };
        var target = Foe(1, new Point(108, 100));
        var crowd = Enumerable.Range(0, 5).Select(i => Foe((uint)i + 2, new Point(101 + i % 3, 91 + i / 3), kind: MonsterId.DoomKnight)).ToList();
        f.World.Monsters.AddRange([target, .. crowd]);
        if (!hurt)
            foreach (var m in crowd)
                f.Roles.Unhurt.Add(m.Id);
        var context = f.Context(target);
        context.Session.MovesWithoutAttack = 4;

        Assert.Equal(hurt ? TacticResult.Handled : TacticResult.End("no shot"), await tactic.TryAsync(context));
        Assert.Equal(hurt, f.Clock.Waits.Contains("LineOfSight.WaitRound"));
    }

    [Fact]
    public async Task A_wall_with_no_way_round_ends_the_fight()
    {
        // Walled in: a ring round them.
        var ring = new List<Point>();
        for (var d = -3; d <= 3; d++)
            ring.AddRange([new Point(100 + d, 97), new Point(100 + d, 103), new Point(97, 100 + d), new Point(103, 100 + d)]);
        var f = new Fixture(grid: Walled(ring));
        var context = f.Context(Foe(1, new Point(110, 100)));
        context.Session.MovesWithoutAttack = 4;
        Assert.Equal(TacticResult.End("no way to it"), (await new LineOfSight(f.Monsters, Positioning(f), f.Movement, f.Reporter, 18).TryAsync(context)));
    }

    // ---- Approach ----

    [Fact]
    public async Task A_target_far_out_of_range_is_hopped_to_and_a_near_one_walked_to()
    {
        var f = new Fixture();
        var tactic = new Approach(f.Monsters, f.Roles.Heart, f.Fight, f.Movement, f.Reporter, 18);
        var reach = f.Context(Foe(1, new Point(130, 100))).Reach;
        Assert.Equal(TacticResult.Handled, await tactic.TryAsync(f.Context(Foe(1, new Point(100 + reach + 14, 100)))));
        var hop = Assert.Single(f.Movement.Blinks);
        Assert.InRange(hop.Point.DistanceTo(Here), 9, 18);
        Assert.Empty(f.Fight.Walks);
        Assert.Equal(TacticResult.Handled, await tactic.TryAsync(f.Context(Foe(2, new Point(100 + reach + 3, 100)))));
        Assert.Single(f.Fight.Walks);
        Assert.Single(f.Movement.Blinks);
    }

    [Fact]
    public async Task Too_far_and_a_hop_dear_the_character_walks_closer_then_teleports_then_gives_it_up()
    {
        var f = new Fixture();
        var tactic = new Approach(f.Monsters, f.Roles.Heart, f.Fight, f.Movement, f.Reporter, 18) { HopIsDear = _ => true };
        var target = Foe(1, new Point(130, 100));
        var context = f.Context(target);
        Assert.Equal(TacticResult.Handled, (await tactic.TryAsync(context)));
        var walk = Assert.Single(f.Fight.Walks);
        Assert.InRange(walk.DistanceTo(Here), 4, 6.5);
        Assert.Contains("closer to the Zombie, still out of range", f.Reporter.Told);
        // (The fake never moves them.) The second walk that got them nowhere: a teleport towards it, 6 or more from it.
        Assert.Equal(TacticResult.Handled, (await tactic.TryAsync(context)));
        var hop = Assert.Single(f.Movement.Blinks);
        Assert.True(hop.Quick && !hop.Fleeing && hop.Point.DistanceTo(target.Position) >= 6);
        Assert.Equal(TacticResult.End("no shot"), (await tactic.TryAsync(context)));
        // In casting range: not this rule's tick.
        Assert.Equal(TacticResult.Pass, (await tactic.TryAsync(f.Context(Foe(2, new Point(115, 100))))));
    }

    // (Kited to 15.6 from Diablo with a skill that flies 15: four steps back at them each time, run3879 and run3880.)
    [Fact]
    public async Task One_whose_body_is_in_range_is_not_walked_closer_to()
    {
        var f = new Fixture();
        var tactic = new Approach(f.Monsters, f.Roles.Heart, f.Fight, f.Movement, f.Reporter, 18);
        var reach = f.Context(Foe(1, new Point(130, 100))).Reach;
        Assert.Equal(TacticResult.Pass, await tactic.TryAsync(f.Context(Foe(2, new Point(100 + reach + 1, 100), MonsterId.Diablo, MonsterType.Unique))));
        Assert.Empty(f.Fight.Walks);
        Assert.Equal(TacticResult.Handled, await tactic.TryAsync(f.Context(Foe(3, new Point(100 + reach + 2, 100), MonsterId.Diablo, MonsterType.Unique))));
        Assert.Single(f.Fight.Walks);
    }

    // (17 Tornados from 9 off for 2 % of Mephisto's life: run4086 11:37:55, 25 December 2026.)
    [Theory]
    [InlineData(7, 1)]
    [InlineData(15, 0)]
    public async Task A_build_that_casts_from_close_by_walks_up_to_a_boss_all_the_way(int reach, int walks)
    {
        var f = new Fixture();
        var tactic = new Approach(f.Monsters, f.Roles.Heart, f.Fight, f.Movement, f.Reporter, 18);
        await tactic.TryAsync(f.Context(Foe(1, new Point(100 + reach + 1, 100), MonsterId.Mephisto, MonsterType.Unique), reach: reach));
        Assert.Equal(walks, f.Fight.Walks.Count);
    }

    // (Hell's Jail, run3600 00:24:13-21: eight seconds of fights ended with no attack, each left for a Bone Mage given up before.)
    // (Among six Doom Knights and two Venom Lords on the way to "a spot clear of them", 93 % to 44 %; run3876 21:44:01, 22 December 2026.)
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task On_foot_no_spot_to_shoot_from_is_walked_to_in_the_crowd_the_way_led_into(bool blinks)
    {
        var f = new Fixture();
        f.Movement.Blink = blinks;
        var tactic = new Approach(f.Monsters, f.Roles.Heart, f.Fight, f.Movement, f.Reporter, 18) { Blacklist = f.Blacklist, Positioning = Positioning(f) };
        var target = Foe(1, new Point(130, 100));
        Monster[] crowd = [Foe(2, new Point(112, 97)), Foe(3, new Point(112, 103)), Foe(4, new Point(113, 100))];
        f.World.Monsters.AddRange([target, .. crowd]);
        foreach (var one in crowd)
            f.Blacklist.GiveUp(one.Id, TimeSpan.FromSeconds(30));
        Assert.Equal(blinks ? TacticResult.Handled : TacticResult.End("no shot"), await tactic.TryAsync(f.Context(target)));
        Assert.Equal(blinks ? 1 : 0, f.Movement.Moves.Count);
        Assert.Empty(f.Fight.Walks);
    }

    [Fact]
    public async Task One_out_of_range_is_not_left_for_another_in_range_the_fight_has_given_up()
    {
        var f = new Fixture();
        var tactic = new Approach(f.Monsters, f.Roles.Heart, f.Fight, f.Movement, f.Reporter, 18) { HopIsDear = _ => true, Blacklist = f.Blacklist };
        var (target, near) = (Foe(1, new Point(130, 100)), Foe(2, new Point(92, 92)));
        f.World.Monsters.AddRange([target, near]);
        Assert.Equal(TacticResult.End("another in range"), await tactic.TryAsync(f.Context(target)));
        f.Blacklist.GiveUp(near.Id, TimeSpan.FromSeconds(30));
        Assert.Equal(TacticResult.Handled, await tactic.TryAsync(f.Context(target)));
        Assert.Single(f.Fight.Walks);
    }

    // (run3923 14:53:50 and 14:56:24, 23 December 2026: 2.5 s after an Oblivion Knight out of range, then a hold for it behind a wall, with
    // fifteen and eleven monsters at hand.)
    [Fact]
    public async Task On_foot_a_curser_out_of_reach_or_behind_a_wall_is_left_for_one_in_line_and_a_raiser_is_not()
    {
        var walled = Walled(Enumerable.Range(97, 7).Select(y => new Point(105, y)));
        foreach (var (grid, at) in new[] { (null, new Point(130, 100)), (walled, new Point(110, 100)) })
        {
            var f = new Fixture(grid: grid);
            var caster = new CharacterProfileProvider([Profiles.BoneNecro with { Class = f.Roles.Heart.Player().Class }]);
            f.Movement.Blink = false;
            var (curser, near) = (Foe(1, at), Foe(2, new Point(100, 108)));
            f.World.Monsters.AddRange([curser, near]);
            var session = new FightSession(curser.Id, curser, "OblivionKnight", f.Now, f.Now.AddSeconds(12)) { KillFirstOf = () => 1 };
            IFightTactic tactic = grid is null
                ? new Approach(f.Monsters, f.Roles.Heart, f.Fight, f.Movement, f.Reporter, 18) { Profiles = caster }
                : new LineOfSight(f.Monsters, Positioning(f), f.Movement, f.Reporter, 18) { Profiles = caster };
            Assert.Equal(TacticResult.End("another in range"), await tactic.TryAsync(new FightContext(session, f.Roles.Character, curser, f.Roles.GridHere)));
            Assert.Equal(near.Id, session.Another?.Id);
            // One that raises others keeps its rank, and so does a curser for one who hops to it.
            Assert.Equal(2, AnotherTarget.RankOutOfReach(2, f.Roles.Heart.Player(), caster, f.Movement));
            f.Movement.Blink = true;
            Assert.Equal(1, AnotherTarget.RankOutOfReach(1, f.Roles.Heart.Player(), caster, f.Movement));
            // Nor does one who hops walk round the wall to whoever matters no more than the one in line (Geleb Flamefinger, run4218 04:31:55-04:32:03).
            if (grid is not null)
            {
                var plain = new FightSession(curser.Id, curser, "Geleb Flamefinger", f.Now, f.Now.AddSeconds(12));
                Assert.Equal(TacticResult.End("another in range"), await tactic.TryAsync(new FightContext(plain, f.Roles.Character, curser, f.Roles.GridHere)));
                Assert.Empty(f.Movement.Moves);
            }
        }
    }

    [Fact]
    public async Task Closer_is_never_walked_into_a_crowd_or_beside_a_champion()
    {
        var f = new Fixture();
        var tactic = new Approach(f.Monsters, f.Roles.Heart, f.Fight, f.Movement, f.Reporter, 18);
        f.World.Monsters.Add(Foe(2, new Point(106, 103), type: MonsterType.Champion));
        // (The champion by the way closer is in their range too: fought first, and no step taken at the one out of range.)
        Assert.Equal(TacticResult.End("another in range"), (await tactic.TryAsync(f.Context(Foe(1, new Point(130, 100))))));
        Assert.Empty(f.Fight.Walks);
    }

    // (run3665 21:32:15-33, 19 December 2026: a War Cry Barbarian gave up twenty Devilkins and Bone Mages in the Barracks,
    // "not walking into them", while they cursed them and killed their mercenary.)
    [Fact]
    public async Task One_who_fights_at_arm_s_length_walks_into_the_crowd_their_blows_are_for()
    {
        var f = new Fixture();
        var melee = new CharacterProfileProvider([Profiles.WarCryBarb with { Class = f.Roles.Heart.Player().Class }]);
        var tactic = new Approach(f.Monsters, f.Roles.Heart, f.Fight, f.Movement, f.Reporter, 18) { Profiles = melee };
        f.World.Monsters.AddRange([Foe(2, new Point(106, 104)), Foe(3, new Point(107, 96)), Foe(4, new Point(108, 103))]);
        Assert.Equal(TacticResult.Handled, await tactic.TryAsync(new FightContext(f.Context(Foe(1, new Point(130, 100))).Session, f.Roles.Character, Foe(1, new Point(130, 100)), f.Roles.GridHere) { Reach = 3 }));
        Assert.Single(f.Fight.Walks);
        // (And one whose hammers go round them: four Cloud Stalkers given up in half a second, run3959 22:33:46.)
        var phase = Profiles.Hammerdin.Phases[^1];
        var hammers = new CharacterProfileProvider([Profiles.WarCryBarb with { Class = f.Roles.Heart.Player().Class, Style = phase.Style, Skills = phase.Skills }]);
        var standing = new Approach(f.Monsters, f.Roles.Heart, f.Fight, f.Movement, f.Reporter, 18) { Profiles = hammers };
        Assert.Equal(TacticResult.Handled, await standing.TryAsync(new FightContext(f.Context(Foe(1, new Point(130, 100))).Session, f.Roles.Character, Foe(1, new Point(130, 100)), f.Roles.GridHere) { Reach = 3 }));
        Assert.Equal(2, f.Fight.Walks.Count);
        // (One who fights from range keeps out of it.)
        var ranged = new Approach(f.Monsters, f.Roles.Heart, f.Fight, f.Movement, f.Reporter, 18) { Profiles = CharacterProfileProvider.Default };
        Assert.Equal(TacticVerdict.End, (await ranged.TryAsync(f.Context(Foe(1, new Point(130, 100))))).Verdict);
        Assert.Equal(2, f.Fight.Walks.Count);
    }

    // (Witch Doctor Endugu 2 off and given up at 59 % of its life, the step round it blocked: run3960 22:49:25, 23 December 2026.)
    [Fact]
    public async Task One_whose_hammers_would_pass_by_steps_round_the_target_by_another_way_when_one_is_blocked_and_attacks_between()
    {
        var f = new Fixture();
        var phase = Profiles.Hammerdin.Phases[^1];
        var hammers = new CharacterProfileProvider([Profiles.WarCryBarb with { Class = f.Roles.Heart.Player().Class, Style = phase.Style, Skills = phase.Skills }]);
        var tactic = new MoveIntoReach(f.Movement, f.Roles.Heart, f.Reporter, profiles: hammers);
        var (x, y) = (f.Roles.Character.Position.X, f.Roles.Character.Position.Y);
        var beside = f.Context(Foe(1, new Point(x + 2, y)));
        // (The character does not move here: each walk is blocked. Another spot the second time, then an attack.)
        Assert.Equal(TacticResult.Handled, await tactic.TryAsync(beside));
        Assert.Equal(TacticResult.Handled, await tactic.TryAsync(beside));
        Assert.Equal(TacticResult.Pass, await tactic.TryAsync(beside));
        Assert.Equal(2, beside.Session.BlockedSpots.Count);
        // After the attack a third spot is tried, not the rest of the fight stood out of the hammers' way (run3963 23:36:34-56).
        beside.Session.MovesWithoutAttack = 0;
        Assert.Equal(TacticResult.Handled, await tactic.TryAsync(beside));
        Assert.Equal(3, beside.Session.BlockedSpots.Count);
        Assert.Equal(TacticResult.Pass, await tactic.TryAsync(f.Context(Foe(2, new Point(x - 2, y - 1)))));
        // One a step further off: another spot the second time too, not the same one behind the pack again (run4629 22:46:20-34).
        var further = f.Context(Foe(3, new Point(x + 6, y)));
        await tactic.TryAsync(further);
        await tactic.TryAsync(further);
        Assert.Equal(2, further.Session.BlockedSpots.Count);
        Assert.True(further.Session.BlockedSpots.First().DistanceTo(further.Session.BlockedSpots.Last()) >= 2);
    }

    [Fact]
    public async Task One_step_to_where_the_hammers_come_to_more_of_a_pack_and_then_hammers()
    {
        var f = new Fixture();
        var phase = Profiles.Hammerdin.Phases[^1];
        var hammers = new CharacterProfileProvider([Profiles.WarCryBarb with { Class = f.Roles.Heart.Player().Class, Style = phase.Style, Skills = phase.Skills }]);
        var walk = new MoveIntoReach(f.Movement, f.Roles.Heart, f.Reporter, profiles: hammers) { Monsters = f.Monsters, Time = f.Clock.Time };
        var attack = new KeptAttack();
        var throws = new PressingAttacker(f.Monsters, attack, f.Clock) { Profiles = hammers, StepsFirst = walk.StepsForMore };
        var (x, y) = (f.Roles.Character.Position.X, f.Roles.Character.Position.Y);
        f.World.Monsters.AddRange([Foe(1, new Point(x + 1, y + 3)), Foe(2, new Point(x, y + 4)), Foe(3, new Point(x + 2, y + 4))]);
        var context = f.Context(f.World.Monsters[2]);
        Assert.Equal(TacticResult.Pass, await throws.TryAsync(context));
        Assert.Equal(TacticResult.Handled, await walk.TryAsync(context));
        Assert.Single(f.Movement.Moves);
        // Once: then they are thrown from there, and only when the pack has had time to move is another place looked for.
        Assert.False(walk.StepsForMore(context));
        Assert.Equal(TacticResult.Handled, await throws.TryAsync(context));
        Assert.Single(attack.Attacks);
        f.Clock.Fake.Advance(TimeSpan.FromSeconds(3));
        Assert.True(walk.StepsForMore(f.Context(f.World.Monsters[2])));
        // By their own portal, as far off as a step aside goes, that place is none: none is walked to that leads further from it.
        var place = f.Movement.Moves[0].To;
        var portal = place.X != x ? new Point(x - 15 * Math.Sign(place.X - x), y) : new Point(x, y - 15 * Math.Sign(place.Y - y));
        Assert.True(place.DistanceTo(portal) > ByOwnPortal.Near);
        await new MoveIntoReach(f.Movement, f.Roles.Heart, f.Reporter, profiles: hammers) { Monsters = f.Monsters, Time = f.Clock.Time, Portal = _ => portal }.TryAsync(f.Context(f.World.Monsters[2]));
        Assert.All(f.Movement.Moves.Skip(1), m => Assert.True(m.To.DistanceTo(portal) <= ByOwnPortal.Near));
        // One alone has the steps of its own.
        f.World.Monsters.RemoveRange(1, 2);
        Assert.False(walk.StepsForMore(f.Context(f.World.Monsters[0])));
    }

    // (45 hammers at a Rock Worm Egg from one place and not one hurt it: run4649 03:30:15, 2 January 2027.)
    [Fact]
    public async Task One_whose_hammers_take_nothing_off_the_target_again_and_again_takes_another_place()
    {
        var f = new Fixture();
        var phase = Profiles.Hammerdin.Phases[^1];
        var hammers = new CharacterProfileProvider([Profiles.WarCryBarb with { Class = f.Roles.Heart.Player().Class, Style = phase.Style, Skills = phase.Skills }]);
        var tactic = new MoveIntoReach(f.Movement, f.Roles.Heart, f.Reporter, profiles: hammers);
        var (x, y) = (f.Roles.Character.Position.X, f.Roles.Character.Position.Y);
        var egg = f.Context(Foe(1, new Point(x - 2, y - 2)));
        egg.Session.CastsWithoutDamage = 3;
        Assert.Equal(TacticResult.Pass, await tactic.TryAsync(egg));
        egg.Session.CastsWithoutDamage = 4;
        Assert.Equal(TacticResult.Handled, await tactic.TryAsync(egg));
        Assert.Equal(0, egg.Session.CastsWithoutDamage);
        Assert.Contains(f.Roles.Character.Position, egg.Session.VainSpots);
        Assert.True(f.Movement.Moves[^1].To.DistanceTo(f.Roles.Character.Position) >= 2);
    }

    // (run3894 07:53:10, 23 December 2026: one Hungry Dead kept a Necromancer with no mana from Blood Raven, whom the wand hurt.)
    [Fact]
    public async Task A_caster_down_to_their_weapon_walks_past_one_plain_monster_but_not_into_a_pack()
    {
        var f = new Fixture();
        var tactic = new Approach(f.Monsters, f.Roles.Heart, f.Fight, f.Movement, f.Reporter, 18) { Profiles = CharacterProfileProvider.Default };
        var foe = Foe(1, new Point(130, 100));
        FightContext Dry() => new(f.Context(foe).Session, f.Roles.Character, foe, f.Roles.GridHere) { Reach = CastReach.Least };
        f.World.Monsters.Add(Foe(2, new Point(108, 104)));
        Assert.Equal(TacticResult.Handled, await tactic.TryAsync(Dry()));
        Assert.Single(f.Fight.Walks);
        f.World.Monsters.AddRange([Foe(3, new Point(109, 96)), Foe(4, new Point(109, 103))]);
        Assert.Equal(TacticVerdict.End, (await tactic.TryAsync(Dry())).Verdict);
        Assert.Single(f.Fight.Walks);
    }

    // (run3667 21:48:48-21:49:00, 19 December 2026: a Barbarian walked 12 s after a Dark Shaman that kept away, the pack a
    // step off unhit, their weapon's reach of 3 finding none of it.)
    [Fact]
    public async Task One_who_swings_turns_on_another_a_step_away_before_walking_further()
    {
        var f = new Fixture();
        var tactic = new Approach(f.Monsters, f.Roles.Heart, f.Fight, f.Movement, f.Reporter, 18) { Blacklist = f.Blacklist };
        var (target, near) = (Foe(1, new Point(130, 100)), Foe(2, new Point(105, 100)));
        f.World.Monsters.AddRange([target, near]);
        var context = new FightContext(f.Context(target).Session, f.Roles.Character, target, f.Roles.GridHere) { Reach = 3 };
        Assert.Equal(TacticResult.End("another in range"), await tactic.TryAsync(context));
        Assert.Empty(f.Fight.Walks);
        // One further off than their target is not turned to: they walk on.
        var further = new FightContext(f.Context(near).Session, f.Roles.Character, near, f.Roles.GridHere) { Reach = 3 };
        f.World.Monsters.Remove(target);
        f.World.Monsters.Add(Foe(1, new Point(106, 100)));
        Assert.NotEqual(TacticResult.End("another in range"), await tactic.TryAsync(further));
    }

    // (Radament left 10 away for the dead they raised, again and again: run3677 23:09-23:17.)
    [GoldenFact]
    public async Task A_raiser_is_not_left_for_what_they_raise()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var tactic = new Approach(f.Monsters, f.Roles.Heart, f.Fight, f.Movement, f.Reporter, 18) { Blacklist = f.Blacklist };
        var (shaman, near) = (Foe(1, new Point(110, 100), kind: MonsterId.FallenShaman), Foe(2, new Point(103, 100), kind: MonsterId.Fallen));
        f.World.Monsters.AddRange([shaman, near]);
        var session = new FightSession(shaman.Id, shaman, "FallenShaman", f.Now, f.Now.AddSeconds(12)) { KillFirstOf = () => f.Monsters.KillFirstRank(shaman) };
        Assert.True(session.KillFirst > 0);
        Assert.NotEqual(TacticResult.End("another in range"), await tactic.TryAsync(new FightContext(session, f.Roles.Character, shaman, f.Roles.GridHere) { Reach = 3 }));
        // A plain one is left for the one a step away, as before.
        var plain = new FightSession(shaman.Id, shaman, "FallenShaman", f.Now, f.Now.AddSeconds(12));
        Assert.Equal(TacticResult.End("another in range"), await tactic.TryAsync(new FightContext(plain, f.Roles.Character, shaman, f.Roles.GridHere) { Reach = 3 }));
    }

    // (Radament 18 off behind some twenty skeletons, a Tornado's reach of 7, and no attack in 2.4 s: run4327 08:18:55-57.)
    [Theory]
    [InlineData(4, 7, false, true)]
    [InlineData(3, 7, false, false)]
    [InlineData(4, 20, false, false)]
    [InlineData(4, 7, true, false)]
    public async Task On_foot_with_a_crowd_in_reach_of_a_spell_cast_from_close_by_a_raiser_out_of_reach_waits(int crowd, int reach, bool hops, bool waits)
    {
        var f = new Fixture();
        f.Movement.Blink = hops;
        var caster = new CharacterProfileProvider([Profiles.BoneNecro with { Class = f.Roles.Heart.Player().Class }]);
        var raiser = Foe(1, new Point(130, 100));
        f.World.Monsters.Add(raiser);
        f.World.Monsters.AddRange(Enumerable.Range(0, crowd).Select(n => Foe((uint)(n + 2), new Point(104, 98 + n))));
        var session = new FightSession(raiser.Id, raiser, "Radament", f.Now, f.Now.AddSeconds(12)) { KillFirstOf = () => 2 };
        var tactic = new Approach(f.Monsters, f.Roles.Heart, f.Fight, f.Movement, f.Reporter, 18) { Profiles = caster };
        var result = await tactic.TryAsync(new FightContext(session, f.Roles.Character, raiser, f.Roles.GridHere) { Reach = reach });
        Assert.Equal(waits, result == TacticResult.End("another in range"));
    }

    /// <summary>One on its way to them is let come; one that stands is walked to, whatever it is.</summary>
    [Theory]
    [InlineData(MonsterId.UndeadStygianDoll)]
    [InlineData(MonsterId.Zombie)]
    public async Task One_that_comes_by_itself_is_not_walked_to(MonsterId kind)
    {
        var f = new Fixture();
        var motion = new MonsterMotionTracker(f.Clock.Time);
        var tactic = new Approach(f.Monsters, f.Roles.Heart, f.Fight, f.Movement, f.Reporter, 18) { Motion = motion, Clock = f.Clock };
        motion.Read([Foe(1, new Point(136, 100), kind: kind)]);
        f.Clock.Fake.Advance(TimeSpan.FromMilliseconds(600));
        var target = Foe(1, new Point(126, 100), kind: kind);
        motion.Read([target]);
        Assert.Equal(TacticResult.Handled, await tactic.TryAsync(f.Context(target)));
        Assert.Empty(f.Fight.Walks);
        for (var i = 0; i < 3; i++)
        {
            f.Clock.Fake.Advance(TimeSpan.FromMilliseconds(600));
            motion.Read([target]);
        }

        Assert.Equal(TacticResult.Handled, await tactic.TryAsync(f.Context(target)));
        Assert.Single(f.Fight.Walks);
    }

    // (24 steps back towards an Oblivion Knight, into the six that ran ahead of it: run4001 13:10:53-13:10:55, 24 December 2026.)
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_pack_on_its_way_is_let_come_by_one_who_casts_from_afar_not_walked_into(bool running)
    {
        var f = new Fixture();
        var motion = new MonsterMotionTracker(f.Clock.Time);
        var caster = new CharacterProfileProvider([CharacterProfileProvider.Default.For(f.Roles.Heart.Player())]);
        var tactic = new Approach(f.Monsters, f.Roles.Heart, f.Fight, f.Movement, f.Reporter, 18) { HopIsDear = _ => true, Motion = motion, Clock = f.Clock, Profiles = caster };
        var target = Foe(1, new Point(136, 100));
        Monster[] At(int x) => [target, Foe(2, new Point(x, 98)), Foe(3, new Point(x, 102))];
        motion.Read(At(running ? 134 : 130));
        f.Clock.Fake.Advance(TimeSpan.FromMilliseconds(600));
        f.World.Monsters.AddRange(At(130));
        motion.Read(At(130));
        var context = f.Context(target);
        Assert.Equal(TacticResult.Handled, await tactic.TryAsync(context));
        Assert.Equal(running ? 1 : 0, context.Session.LetComeFrames);
        Assert.Equal(running ? 0 : 1, f.Fight.Walks.Count);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    [InlineData(4, 2)]
    [InlineData(5, 3)]
    public void A_step_back_under_the_traps_keeps_half_of_them_and_two_where_two_shoot(int reaching, int enough) =>
        Assert.Equal(enough, TrapsAtWork.Enough(reaching));

    // (Three sentries laid and left 47 steps behind within nine seconds, one of the five out of reach: run4556 00:38:47-00:38:56, 31 December 2026.)
    [Theory]
    [InlineData(5, true, true)]
    [InlineData(4, false, true)]
    [InlineData(2, false, true)]
    [InlineData(1, false, false)]
    [InlineData(1, true, true)] // all the mana pays for
    [InlineData(0, true, false)]
    public void A_trapper_stays_under_the_traps_that_shoot_though_not_all_of_them_do(int reaching, bool all, bool stays) =>
        Assert.Equal(stays, TrapsAtWork.IsWorthStayingUnder(reaching, () => all));

    // (run3945 19:40:18, 23 December 2026: a Ghost let come 41 times in four seconds and given up without a swing.)
    // (And run4156 09:19:34, 26 December 2026: a Carver let come 39 times by a Warlock, who casts from afar and waits a little longer.)
    [Theory]
    [InlineData(true, 5)]
    [InlineData(false, 2)]
    public async Task A_target_is_let_come_for_a_moment_and_then_walked_to(bool swings, int ofASecond)
    {
        var f = new Fixture();
        var motion = new MonsterMotionTracker(f.Clock.Time);
        var build = new CharacterProfileProvider([(swings ? Profiles.WarCryBarb : Profiles.BoneNecro) with { Class = f.Roles.Heart.Player().Class }]);
        var tactic = new Approach(f.Monsters, f.Roles.Heart, f.Fight, f.Movement, f.Reporter, 18) { Motion = motion, Clock = f.Clock, Profiles = build };
        motion.Read([Foe(1, new Point(136, 100))]);
        f.Clock.Fake.Advance(TimeSpan.FromMilliseconds(600));
        var target = Foe(1, new Point(126, 100));
        motion.Read([target]);
        var context = f.Context(target);
        Assert.Equal(TacticResult.Handled, await tactic.TryAsync(context));
        Assert.Equal(1, context.Session.LetComeFrames);
        Assert.Empty(f.Fight.Walks);

        // (By the clock: a look that took the whole of it is all of it.)
        f.Clock.Fake.Advance(TimeSpan.FromSeconds(1.04 / ofASecond));
        target = Foe(1, new Point(122, 100));
        motion.Read([target]);
        context = new FightContext(context.Session, context.Player, target, f.Roles.GridHere) { Reach = context.Reach };
        Assert.Equal(TacticResult.Handled, await tactic.TryAsync(context));
        Assert.True(context.Session.LetComeFrames >= D2Dotnet.Automation.World.GameFrames.PerSecond / ofASecond, $"{context.Session.LetComeFrames} frames counted");
        motion.Read([target]);
        Assert.Equal(TacticResult.Handled, await tactic.TryAsync(context));
        Assert.Single(f.Fight.Walks);
    }

    // ---- Kite ----

    [GoldenFact]
    public async Task Two_at_arm_s_length_are_stepped_back_from_and_one_at_good_health_is_not()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var tactic = new Kite(f.Monsters, f.Hazards, new FlinchWatch(f.Clock.Time), f.Movement, f.Roles, f.Reporter, f.Clock);
        var target = Foe(1, new Point(102, 100));
        f.World.Monsters.Add(target);
        Assert.Equal(TacticResult.Pass, (await tactic.TryAsync(f.Context(target))));
        f.World.Monsters.Add(Foe(2, new Point(100, 102)));
        var context = f.Context(target);
        Assert.Equal(TacticResult.Handled, (await tactic.TryAsync(context)));
        Assert.Equal(1, context.Session.Kites);
        Assert.Equal(Here, context.Session.KiteFrom);
        var hop = Assert.Single(f.Movement.Blinks);
        Assert.True(hop.Point.DistanceTo(new Point(102, 100)) >= 8 && hop.Point.DistanceTo(new Point(100, 102)) >= 8);
        Assert.True(hop is { Quick: true, Fleeing: false });
        Assert.Contains("stepping back from the Zombie", f.Reporter.Told);
        // (The fake moves never move them.) A step back that got them nowhere: no more of them this fight (6 with Teleport
        // and no boss about), the character fights from here.
        f.Clock.Fake.Advance(TimeSpan.FromSeconds(2));
        Assert.Equal(TacticResult.Pass, (await tactic.TryAsync(context)));
        Assert.Equal(6, context.Session.Kites);
        Assert.Null(context.Session.KiteFrom);
        Assert.Single(f.Movement.Blinks);
    }

    // (One of Lord De Seis's Doom Knights ran up over two casts and struck 55 % to 11 %: run4048 01:10:06, 25 December 2026.)
    [GoldenTheory]
    [InlineData(MonsterType.Minion, 2u, 9, true, true)] // a guard running up
    [InlineData(MonsterType.Minion, 1u, 9, true, false)] // standing there
    [InlineData(MonsterType.Minion, 2u, 25, true, false)] // far off still
    [InlineData(MonsterType.Minion, 2u, 9, false, false)] // on foot
    [InlineData(MonsterType.Normal, 2u, 9, true, false)] // an ordinary one
    [InlineData(MonsterType.Minion, 2u, 9, true, false, 5000)] // one whose blows are little to them
    [InlineData(MonsterType.SuperUnique, 2u, 9, true, true)] // the boss itself
    [InlineData(MonsterType.Unique, 2u, 9, true, true, 5000)] // whatever its kind's own blows are
    [InlineData(MonsterType.SuperUnique, 1u, 9, true, false)] // standing there
    [InlineData(MonsterType.SuperUnique, 2u, 25, true, false)] // far off still
    [InlineData(MonsterType.SuperUnique, 2u, 9, false, false)] // on foot
    public async Task A_boss_or_one_of_its_guards_running_up_is_hopped_from_before_it_is_there(MonsterType type, uint mode, int off, bool blinks, bool steps, int life = 200)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.Movement.Blink = blinks;
        var tactic = new Kite(f.Monsters, f.Hazards, new FlinchWatch(f.Clock.Time), f.Movement, f.Roles, f.Reporter, f.Clock);
        f.Roles.Character = f.Roles.Character with { Stats = new StatList([.. f.Roles.Character.Stats.Where(s => s.Id != StatId.Life && s.Id != StatId.MaxLife), new(StatId.Life, life), new(StatId.MaxLife, life)]) };
        var guard = Foe(1, new Point(100 + off, 100), kind: MonsterId.DoomKnight) with { Type = type, Mode = mode };
        f.World.Monsters.Add(guard);
        Assert.Equal(steps ? TacticResult.Handled : TacticResult.Pass, await tactic.TryAsync(f.Context(guard)));
    }

    // (Two Blood Lords 6 and 8 off, one of them striking: no step back, and the character dead 3 s later; run4302 03:23:34-03:23:38, 28 December 2026.)
    [GoldenTheory]
    [InlineData(MonsterId.BloodLord6, true)] // its weapon reaches four farther
    [InlineData(MonsterId.Zombie, false)] // out of its reach
    public async Task Two_that_strike_from_farther_off_are_stepped_back_from_too(MonsterId kind, bool steps)
    {
        const uint striking = 5;
        var f = new Fixture(GoldenGame.Install!.Data);
        f.Movement.Blink = true;
        var tactic = new Kite(f.Monsters, f.Hazards, new FlinchWatch(f.Clock.Time), f.Movement, f.Roles, f.Reporter, f.Clock);
        var near = Foe(1, new Point(106, 100), kind: kind) with { Mode = striking };
        f.World.Monsters.Add(near);
        f.World.Monsters.Add(Foe(2, new Point(100, 107), kind: kind) with { Mode = striking });
        Assert.Equal(steps ? TacticResult.Handled : TacticResult.Pass, await tactic.TryAsync(f.Context(near)));
    }

    // (A Doom Knight of Lord De Seis's ran up on their platform with lava round it, no spot to walk to, and no hop was looked for: 100 % to 22 % in 2 s; run4246 11:04:30,
    // 27 December 2026.)
    [GoldenFact]
    public async Task From_one_guard_that_strikes_hard_the_hop_goes_across_what_cannot_be_walked()
    {
        // (Eight by five of ground with them both on it, a gap of six round it, and ground again.)
        var gap = from x in Enumerable.Range(93, 20) from y in Enumerable.Range(92, 17) where x is < 99 or > 106 || y is < 98 or > 102 select new Point(x, y);
        var f = new Fixture(GoldenGame.Install!.Data, Walled(gap));
        var tactic = new Kite(f.Monsters, f.Hazards, new FlinchWatch(f.Clock.Time), f.Movement, f.Roles, f.Reporter, f.Clock);
        f.Roles.Character = f.Roles.Character with { Stats = new StatList([.. f.Roles.Character.Stats.Where(s => s.Id != StatId.Life && s.Id != StatId.MaxLife), new(StatId.Life, 200), new(StatId.MaxLife, 200)]) };
        var guard = Foe(1, new Point(106, 100), kind: MonsterId.DoomKnight) with { Type = MonsterType.Minion, Mode = 2 };
        f.World.Monsters.Add(guard);
        Assert.Equal(TacticResult.Handled, await tactic.TryAsync(f.Context(guard)));
        Assert.True(Assert.Single(f.Movement.Blinks).Point.DistanceTo(guard.Position) >= OutOfThePack.Clear);
    }

    // (Stepped back to 8 from the nearest, the pack beside the character again by the next cast: run4032 22:29:29, 24 December 2026.)
    [GoldenTheory]
    [InlineData(2, true)] // from two, with the mana for it: as far as every hop out goes
    [InlineData(2, false)] // on foot, a short run
    public async Task A_step_back_by_a_hop_lands_as_far_off_as_any_hop_out(int beside, bool blinks)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.Movement.Blink = blinks;
        var tactic = new Kite(f.Monsters, f.Hazards, new FlinchWatch(f.Clock.Time), f.Movement, f.Roles, f.Reporter, f.Clock);
        var pack = Enumerable.Range(0, beside).Select(i => Foe((uint)i + 1, new Point(102, 100 + i))).ToList();
        f.World.Monsters.AddRange(pack);
        Assert.Equal(TacticResult.Handled, await tactic.TryAsync(f.Context(pack[0])));
        var to = blinks ? Assert.Single(f.Movement.Blinks).Point : Assert.Single(f.Movement.Moves).To;
        Assert.Equal(blinks, pack.All(m => m.Position.DistanceTo(to) >= OutOfThePack.Clear));
    }

    // (Put down beside three Grotesques, the first spot 8 off them all on the way, and dead within the second: run4242 10:02:24, 27 December 2026.)
    [GoldenFact]
    public async Task With_no_landing_clear_of_them_all_a_hop_back_goes_to_the_farthest_there_is()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var tactic = new Kite(f.Monsters, f.Hazards, new FlinchWatch(f.Clock.Time), f.Movement, f.Roles, f.Reporter, f.Clock);
        var target = Foe(1, new Point(102, 100));
        var beside = Foe(2, new Point(100, 102));
        // (One every 17 steps all round: nowhere more than 12 off the nearest.)
        var round = from x in Enumerable.Range(-5, 11) from y in Enumerable.Range(-5, 11) where (x, y) != (0, 0) select new Point(100 + 17 * x, 100 + 17 * y);
        f.World.Monsters.AddRange([target, beside, .. round.Select((p, i) => Foe((uint)i + 3, p))]);
        Assert.Equal(TacticResult.Handled, await tactic.TryAsync(f.Context(target)));
        var to = Assert.Single(f.Movement.Blinks).Point;
        Assert.InRange(f.World.Monsters.Min(m => m.Position.DistanceTo(to)), 11, OutOfThePack.Clear);
    }

    // (A walk of 4 from Hephasto, the next step given up for it, and one blow of 870: run4242 10:07:26, 27 December 2026.)
    [GoldenTheory]
    [InlineData(MonsterType.SuperUnique, true)]
    [InlineData(MonsterType.Normal, false)] // an ordinary one: no more steps that get them nowhere
    public async Task A_unique_that_strikes_hard_is_hopped_from_again_though_the_last_step_got_them_nowhere(MonsterType type, bool hops)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var tactic = new Kite(f.Monsters, f.Hazards, new FlinchWatch(f.Clock.Time), f.Movement, f.Roles, f.Reporter, f.Clock);
        f.Roles.Character = f.Roles.Character with { Stats = new StatList([.. f.Roles.Character.Stats.Where(s => s.Id != StatId.Life && s.Id != StatId.MaxLife), new(StatId.Life, 100), new(StatId.MaxLife, 200)]) };
        var smith = Foe(1, new Point(104, 100), kind: MonsterId.Hephasto) with { Type = type, Mode = 2 };
        f.World.Monsters.Add(smith);
        var context = f.Context(smith);
        (context.Session.KiteFrom, context.Session.KiteLength, context.Session.Kites) = (new Point(100, 100), 4, 1);
        Assert.Equal(hops ? TacticResult.Handled : TacticResult.Pass, await tactic.TryAsync(context));
        if (hops)
            Assert.True(Assert.Single(f.Movement.Blinks).Point.DistanceTo(smith.Position) >= OutOfThePack.Clear);
    }

    // (A quarter of a small pool went into hops of 5 to 7 steps: run3994 11:12:19-11:19, 24 December 2026.)
    [GoldenTheory]
    [InlineData(300, true)]
    [InlineData(106, false)]
    public async Task A_short_step_back_is_run_while_a_hop_is_dear(int pool, bool hops)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var tactic = new Kite(f.Monsters, f.Hazards, new FlinchWatch(f.Clock.Time), f.Movement, f.Roles, f.Reporter, f.Clock) { HopIsDear = p => 24 * 100 >= SkillMana.DearHop * p.GetStat(StatId.MaxMana) };
        var target = Foe(1, new Point(102, 100));
        f.World.Monsters.AddRange([target, Foe(2, new Point(100, 102))]);
        f.Roles.Character = f.Roles.Character with { Stats = new StatList([.. f.Roles.Character.Stats.Where(s => s.Id != StatId.MaxMana), new Stat(StatId.MaxMana, pool)]) };
        Assert.Equal(TacticResult.Handled, await tactic.TryAsync(f.Context(target)));
        Assert.Equal(hops ? 1 : 0, f.Movement.Blinks.Count);
        if (!hops)
            Assert.False(Assert.Single(f.Movement.Moves).Cast);
    }

    // (Step by step out of the ground fought clear, and into the next pack: run3999 12:51:40-12:52:56, 24 December 2026.)
    [GoldenTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_step_back_goes_to_ground_the_character_came_over_before_ground_a_step_back_has_just_reached(bool noted)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.Movement.Blink = false; // (a walk; a hop's landing is every hop out's: OutOfThePack)
        var walked = new D2Dotnet.Automation.World.WalkedGround();
        foreach (var at in new[] { new Point(140, 100), new Point(108, 100), new Point(100, 100) })
            walked.Note(f.Roles.Character.Area, at);
        var tactic = new Kite(f.Monsters, f.Hazards, new FlinchWatch(f.Clock.Time), f.Movement, f.Roles, f.Reporter, f.Clock) { Walked = noted ? walked : null };
        var target = Foe(1, new Point(104, 100));
        f.World.Monsters.AddRange([target, Foe(2, new Point(102, 102))]);
        Assert.Equal(TacticResult.Handled, await tactic.TryAsync(f.Context(target)));
        var to = Assert.Single(f.Movement.Moves).To;
        Assert.Equal(noted, walked.Since(f.Roles.Character.Area, to) <= walked.Since(f.Roles.Character.Area, f.Roles.Character.Position));
    }

    // (A step of 3 done in full read as "got them nowhere", and none after it: run3981 08:09:17, 24 December 2026.)
    [GoldenTheory]
    [InlineData(3, 2, true)]
    [InlineData(3, 1, false)]
    [InlineData(10, 4, true)]
    [InlineData(10, 2, false)]
    public async Task A_step_back_got_them_somewhere_when_the_character_went_half_its_way(int length, int went, bool again)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var tactic = new Kite(f.Monsters, f.Hazards, new FlinchWatch(f.Clock.Time), f.Movement, f.Roles, f.Reporter, f.Clock);
        var target = Foe(1, new Point(102, 100));
        f.World.Monsters.Add(target);
        f.World.Monsters.Add(Foe(2, new Point(100, 102)));
        var context = f.Context(target);
        (context.Session.KiteFrom, context.Session.KiteLength, context.Session.Kites) = (new Point(100 - went, 100), length, 1);
        Assert.Equal(again ? TacticResult.Handled : TacticResult.Pass, await tactic.TryAsync(context));
    }

    // (Among Lord De Seis's Doom Knights a walk of 4 steps got the character nowhere, and the hops were over with it: run4055 03:04:07, 25 December 2026.)
    [GoldenTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Among_three_the_character_cannot_hurt_a_step_that_got_them_nowhere_does_not_end_the_hops(bool unhurt)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var tactic = new Kite(f.Monsters, f.Hazards, new FlinchWatch(f.Clock.Time), f.Movement, f.Roles, f.Reporter, f.Clock);
        f.World.Monsters.AddRange([Foe(1, new Point(102, 100)), Foe(2, new Point(100, 102)), Foe(3, new Point(102, 102))]);
        if (unhurt)
            f.Roles.Unhurt.UnionWith(f.World.Monsters.Select(m => m.Id));
        var context = f.Context(f.World.Monsters[0]);
        (context.Session.KiteFrom, context.Session.KiteLength, context.Session.Kites) = (new Point(100, 100), 10, 1);
        Assert.Equal(unhurt ? TacticResult.Handled : TacticResult.Pass, await tactic.TryAsync(context));
    }

    [GoldenFact]
    public async Task With_a_hop_the_step_back_looks_as_far_as_a_hop_reaches_on_foot_only_a_short_run()
    {
        // (A ring of monsters 12 round them: no spot within a short run is 8 clear of them, as the Doom Knights left none at the
        // Chaos Sanctuary, run3584 22:14:31; one beyond the ring is, within a hop.)
        static IEnumerable<Monster> Ring(uint first) => Enumerable.Range(0, 12).Select(i =>
            Foe(first + (uint)i, new Point(100 + (int)Math.Round(12 * Math.Cos(i * Math.PI / 6)), 100 + (int)Math.Round(12 * Math.Sin(i * Math.PI / 6)))));
        var f = new Fixture(GoldenGame.Install!.Data);
        var tactic = new Kite(f.Monsters, f.Hazards, new FlinchWatch(f.Clock.Time), f.Movement, f.Roles, f.Reporter, f.Clock);
        var target = Foe(1, new Point(102, 100));
        f.World.Monsters.AddRange([target, Foe(2, new Point(100, 102)), .. Ring(10)]);
        var context = f.Context(target);
        Assert.Equal(TacticResult.Handled, await tactic.TryAsync(context));
        var hop = Assert.Single(f.Movement.Blinks).Point;
        Assert.True(hop.DistanceTo(Here) > 14, $"{hop} is within a short run");
        Assert.True(hop.DistanceTo(Here) <= 40, $"{hop} is beyond a hop");

        // On foot (another class, no blink): no spot within the run clear of them all; the character does not walk into the ring,
        // but off the two at arm's length to where there is more room inside it (run3759 02:25:24: no step at all, and
        // the character stood among the Infector of Souls's Venom Lords until dead).
        var walker = new Fixture(GoldenGame.Install!.Data);
        walker.Movement.Blink = false;
        var onFoot = new Kite(walker.Monsters, walker.Hazards, new FlinchWatch(walker.Clock.Time), walker.Movement, walker.Roles, walker.Reporter, walker.Clock);
        walker.World.Monsters.AddRange([target, Foe(2, new Point(100, 102)), .. Ring(10)]);
        Assert.Equal(TacticResult.Handled, await onFoot.TryAsync(walker.Context(target)));
        var step = Assert.Single(walker.Movement.Moves);
        Assert.True(step.To.DistanceTo(new Point(100, 100)) < 10, $"{step.To} is in or beyond the ring");
        Assert.True(step.To.DistanceTo(target.Position) >= 6, $"{step.To} is still beside the target");
    }

    // (Duriel runs 17 a second: half of a fight of 32 s walked backwards, 20 blows taken all the same, run3861 17:41, 22 December 2026.)
    [GoldenTheory]
    [InlineData(MonsterId.Duriel, false, false, false)]
    [InlineData(MonsterId.Duriel, true, false, true)]
    [InlineData(MonsterId.Andariel, false, false, false)]
    [InlineData(MonsterId.Andariel, false, true, true)]
    [InlineData(MonsterId.Radament, false, false, true)]
    public async Task On_foot_no_walk_from_a_boss_that_keeps_up_unless_a_golem_holds_it(MonsterId boss, bool blinks, bool held, bool steps)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.Movement.Blink = blinks;
        var tactic = new Kite(f.Monsters, f.Hazards, new FlinchWatch(f.Clock.Time), f.Movement, f.Roles, f.Reporter, f.Clock);
        var target = Foe(1, new Point(103, 100), boss, MonsterType.Unique);
        f.World.Monsters.Add(target);
        if (held)
            f.World.Monsters.Add(Foe(2, new Point(104, 101), MonsterId.ClayGolem));
        Assert.Equal(steps ? TacticResult.Handled : TacticResult.Pass, await tactic.TryAsync(f.Context(target)));
        Assert.Equal(steps, f.Movement.Moves.Count > 0);
        // (The walk far off, before anything else, by the same measure.)
        var far = new BossKite(f.Monsters, f.Movement, f.Roles.Heart, f.Reporter, f.Lines);
        Assert.Equal(steps ? TacticResult.Handled : TacticResult.Pass, await far.TryAsync(f.Context(target)));
    }

    // (Half a second walked, then the throw with both 4 off, 311 of 407 life: run4180 16:22:26, 26 December 2026.)
    [GoldenTheory]
    [InlineData(MonsterId.UndeadSoulKiller, false)]
    [InlineData(MonsterId.Thrasher, true)]
    public async Task On_foot_no_step_back_from_those_that_blow_up_and_outrun_the_character(MonsterId kind, bool steps)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.Movement.Blink = false;
        var tactic = new Kite(f.Monsters, f.Hazards, new FlinchWatch(f.Clock.Time), f.Movement, f.Roles, f.Reporter, f.Clock);
        var target = Foe(1, new Point(105, 100), kind) with { Mode = 15 };
        f.World.Monsters.AddRange([target, Foe(2, new Point(105, 102), kind) with { Mode = 15 }]);
        Assert.Equal(steps ? TacticResult.Handled : TacticResult.Pass, await tactic.TryAsync(f.Context(target)));
        Assert.Equal(steps, f.Movement.Moves.Count > 0);
    }

    // (Andariel, three trips to town with five traps standing round them: run4095 14:17-14:19, 25 December 2026.)
    [GoldenTheory]
    [InlineData(MonsterId.Andariel, true, 124, true)]
    [InlineData(MonsterId.Andariel, false, 124, false)] // traps still to lay: laid first
    [InlineData(MonsterId.Andariel, true, 80, false)] // the character chilled
    [InlineData(MonsterId.Duriel, true, 124, false)] // faster than the character
    [InlineData(MonsterId.Hephasto, true, 88, true)] // slowed by their Holy Freeze, still the faster: run4101 16:18:53
    public async Task A_boss_slower_than_the_character_is_kept_off_all_fight_long_while_the_traps_shoot(MonsterId who, bool traps, int speed, bool walks)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.Movement.Blink = false;
        var boss = Foe(1, new Point(103, 100), who, MonsterType.Unique);
        f.World.Monsters.Add(boss);
        f.Roles.Character = f.Roles.Character with { Stats = new StatList([.. f.Roles.Character.Stats, new Stat(StatId.VelocityPercent, speed)]) };
        var tactic = new BossKite(f.Monsters, f.Movement, f.Roles.Heart, f.Reporter, f.Lines) { TrapsWork = (_, _) => traps };
        var context = f.Context(boss);
        for (var walk = 0; walk < 5; walk++)
            Assert.Equal(walks ? TacticResult.Handled : TacticResult.Pass, await tactic.TryAsync(context));
    }

    [Theory]
    [InlineData(5, 20, false, 12)] // room to shoot from past what it comes
    [InlineData(10, 20, false, 7)] // none: out of its blows only
    [InlineData(10, 20, true, 15)] // held, the traps shooting: as far off as they are laid from
    [InlineData(10, 8, true, 7)]
    public void A_boss_that_a_companion_holds_is_kept_farther_off(double comes, int reach, bool held, double within) =>
        Assert.Equal(within, BossKite.FledWithin(comes, reach, held));

    // (Hephasto held by the Shadow Master, the character 8 to 9 off for 28 s: run4560 01:56:30, 31 December 2026.)
    [GoldenTheory]
    [InlineData(MonsterId.ShadowMaster, true)]
    [InlineData(MonsterId.LightningSentry, false)] // a trap holds nobody
    public async Task A_trapper_steps_out_of_reach_of_a_boss_while_a_companion_holds_it(MonsterId beside, bool steps)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.Movement.Blink = false;
        var boss = Foe(1, new Point(109, 100), MonsterId.Hephasto, MonsterType.SuperUnique);
        f.World.Monsters.AddRange([boss, Foe(2, new Point(111, 100), beside)]);
        f.Roles.Character = f.Roles.Character with { Stats = new StatList([.. f.Roles.Character.Stats, new Stat(StatId.VelocityPercent, 80)]) };
        Assert.Equal(steps, f.Monsters.AllHeld([boss], f.Roles.Character.Position));
        var tactic = new BossKite(f.Monsters, f.Movement, f.Roles.Heart, f.Reporter, f.Lines) { TrapsWork = (_, _) => true };
        await tactic.TryAsync(f.Context(boss));
        if (steps)
            Assert.True(f.Movement.Moves[^1].To.DistanceTo(boss.Position) > 11);
    }

    // (Walked 22 off, out of sight of four of five traps, all laid anew beside Hephasto: run4484 02:43:14, 30 December 2026.)
    [GoldenTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_walk_round_a_boss_and_the_step_back_stay_under_the_traps(bool bossWalk)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.Movement.Blink = false;
        var boss = bossWalk ? Foe(1, new Point(103, 100), MonsterId.Andariel, MonsterType.Unique) : Foe(1, new Point(103, 100), MonsterId.Thrasher);
        f.World.Monsters.Add(boss);
        if (!bossWalk)
            f.World.Monsters.Add(Foe(2, new Point(103, 101), MonsterId.Thrasher));
        f.Roles.Character = f.Roles.Character with { Stats = new StatList([.. f.Roles.Character.Stats, new Stat(StatId.VelocityPercent, 124)]) };
        // (Only the ground past the boss is in the traps' sight; the nearest way out is the other.)
        static Func<Point, bool> Past(MainPlayer player, Monster monster) => p => p.Y >= 108;
        IFightTactic tactic = bossWalk
            ? new BossKite(f.Monsters, f.Movement, f.Roles.Heart, f.Reporter, f.Lines) { TrapsWork = (_, _) => true, UnderTraps = Past }
            : new Kite(f.Monsters, f.Hazards, new FlinchWatch(f.Clock.Time), f.Movement, f.Roles, f.Reporter, f.Clock) { TrapsWork = (_, _) => true, UnderTraps = Past };
        Assert.Equal(TacticResult.Handled, await tactic.TryAsync(f.Context(boss)));
        Assert.True(f.Movement.Moves[^1].To.Y >= 108);
    }

    // (Six steps back, each farther from it, 42 off as two blows fell: run4488 03:37:28, 30 December 2026.)
    [GoldenTheory]
    [InlineData(15, true)]
    [InlineData(40, false)] // too far to be a way out: the nearest spot, wherever
    public async Task A_step_back_on_foot_stays_by_their_own_portal(int off, bool stays)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.Movement.Blink = false;
        f.World.Monsters.Add(Foe(1, new Point(103, 100), MonsterId.Thrasher));
        f.World.Monsters.Add(Foe(2, new Point(103, 101), MonsterId.Thrasher));
        f.Roles.Character = f.Roles.Character with { Stats = new StatList([.. f.Roles.Character.Stats, new Stat(StatId.VelocityPercent, 124)]) };
        var home = new Point(100, 100 + off);
        var tactic = new Kite(f.Monsters, f.Hazards, new FlinchWatch(f.Clock.Time), f.Movement, f.Roles, f.Reporter, f.Clock) { Portal = _ => home };
        Assert.Equal(TacticResult.Handled, await tactic.TryAsync(f.Context(f.World.Monsters[0])));
        Assert.Equal(stays, f.Movement.Moves[^1].To.DistanceTo(home) <= ByOwnPortal.Near);
    }

    // (Three steps back of 8 to 13 from Diablo, no attack in 10 s: run4087 12:03:05, 25 December 2026.)
    [GoldenTheory]
    [InlineData(7, false)]
    [InlineData(15, true)]
    public async Task On_foot_a_boss_is_not_stepped_back_from_further_than_the_skill_reaches(int reach, bool steps)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.Movement.Blink = false;
        var kite = new Kite(f.Monsters, f.Hazards, new FlinchWatch(f.Clock.Time), f.Movement, f.Roles, f.Reporter, f.Clock);
        var target = Foe(1, new Point(103, 100), MonsterId.Radament, MonsterType.Unique);
        f.World.Monsters.Add(target);
        await kite.TryAsync(f.Context(target, reach: reach));
        Assert.Equal(steps, f.Movement.Moves.Count > 0);
    }

    // (Eight steps back from Corpsefire's mana burners, each walked up again: run4312 05:20:20-05:20:26, 28 December 2026.)
    [GoldenTheory]
    [InlineData(7, false, false)]
    [InlineData(15, false, true)]
    [InlineData(7, true, true)] // a hop away and back costs little
    public async Task On_foot_a_mana_drainer_is_not_stepped_back_from_further_than_the_skill_reaches(int reach, bool blink, bool steps)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.Movement.Blink = blink;
        f.Roles.Character = f.Roles.Character with { RightSkill = SkillId.Tornado };
        var kite = new Kite(f.Monsters, f.Hazards, new FlinchWatch(f.Clock.Time), f.Movement, f.Roles, f.Reporter, f.Clock);
        var target = Foe(1, new Point(105, 100)) with { Mods = [25] };
        f.World.Monsters.Add(target);
        await kite.TryAsync(f.Context(target, reach: reach));
        Assert.Equal(steps, f.Movement.Moves.Count > 0);
    }

    [GoldenFact]
    public async Task A_step_back_waits_for_a_cast_between_steps_a_second_and_a_half_at_most()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var tactic = new Kite(f.Monsters, f.Hazards, new FlinchWatch(f.Clock.Time), f.Movement, f.Roles, f.Reporter, f.Clock);
        var target = Foe(1, new Point(102, 100));
        f.World.Monsters.AddRange([target, Foe(2, new Point(100, 102))]);
        var context = f.Context(target);
        // (No cast since the last step back, a second ago: the character casts first.)
        (context.Session.LastKite, context.Session.Attacks, context.Session.AttacksAtKite) = (f.Now.AddSeconds(-1), 3, 3);
        Assert.Equal(TacticResult.Pass, (await tactic.TryAsync(context)));
        // (One cast since: the next step back, as soon as they are on them again.)
        context.Session.Attacks = 4;
        Assert.Equal(TacticResult.Handled, (await tactic.TryAsync(context)));
        // (No cast got off, but a second and a half has gone by.)
        (context.Session.LastKite, context.Session.KiteFrom, context.Session.Attacks, context.Session.AttacksAtKite) = (f.Now.AddSeconds(-1.6), null, 4, 4);
        Assert.Equal(TacticResult.Handled, (await tactic.TryAsync(context)));
    }

    // ---- ClearLine ----

    [GoldenFact]
    public async Task A_plain_one_in_the_line_to_another_plain_one_is_shot_itself()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var attack = new KeptAttack { StopsAtFirst = true };
        var tactic = new ClearLine(f.Monsters, Positioning(f), attack, f.Fight, f.Reporter, f.Clock);
        var target = Foe(1, new Point(112, 100));
        f.World.Monsters.AddRange([target, Foe(2, new Point(106, 100))]);
        Assert.Equal(TacticResult.Handled, await tactic.TryAsync(f.Context(target)));
        Assert.Equal(["attack 2"], attack.Attacks);
        Assert.Empty(f.Fight.Walks);
    }

    // (Five walks of a few steps beside a Doom Knight, and 57 % to 28 % life: run4040 23:51:40, 24 December 2026.)
    [GoldenTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task One_that_cannot_be_hurt_in_the_line_is_hopped_past_with_a_blink_and_walked_past_without(bool blink)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.Movement.Blink = blink;
        var target = Foe(1, new Point(112, 100));
        f.World.Monsters.AddRange([target, Foe(2, new Point(105, 100), kind: MonsterId.DoomKnight)]);
        f.Roles.Unhurt.Add(new UnitId(2));
        var tactic = new ClearLine(f.Monsters, Positioning(f), new KeptAttack { StopsAtFirst = true }, f.Fight, f.Reporter, f.Clock) { Movement = f.Movement };
        Assert.Equal(TacticResult.Handled, await tactic.TryAsync(f.Context(target)));
        Assert.Equal(blink ? 1 : 0, f.Movement.Blinks.Count);
        Assert.Equal(blink ? 0 : 1, f.Fight.Walks.Count);
    }

    [GoldenFact]
    public async Task One_in_the_line_of_a_bolt_to_a_unique_is_stepped_past_four_times_then_hit()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var attack = new KeptAttack { StopsAtFirst = true };
        var tactic = new ClearLine(f.Monsters, Positioning(f), attack, f.Fight, f.Reporter, f.Clock);
        var target = Foe(1, new Point(112, 100), type: MonsterType.Unique);
        f.World.Monsters.AddRange([target, Foe(2, new Point(106, 100))]);
        var context = f.Context(target);
        Assert.Equal(TacticResult.Handled, (await tactic.TryAsync(context)));
        Assert.Equal(1, context.Session.Repositions);
        Assert.Single(f.Fight.Walks);
        Assert.Contains("past the one in the way to Zombie", f.Reporter.Told);
        context.Session.Repositions = 4;
        Assert.Equal(TacticResult.Handled, (await tactic.TryAsync(context)));
        Assert.Equal(["attack 2"], attack.Attacks);
        // An attack that passes over them: not this rule's.
        Assert.Equal(TacticResult.Pass, (await new ClearLine(f.Monsters, Positioning(f), new KeptAttack(), f.Fight, f.Reporter, f.Clock).TryAsync(context)));
    }

    // (The Infector of Souls's guards, running up: run4005 14:24:53, 24 December 2026.)
    [GoldenFact]
    public async Task One_that_runs_into_the_line_to_a_unique_is_hit_not_walked_round()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var attack = new KeptAttack { StopsAtFirst = true };
        var target = Foe(1, new Point(112, 100), type: MonsterType.Unique);
        f.World.Monsters.AddRange([target, Foe(2, new Point(106, 100)) with { Mode = 2 }]);
        Assert.Equal(TacticResult.Handled, await new ClearLine(f.Monsters, Positioning(f), attack, f.Fight, f.Reporter, f.Clock).TryAsync(f.Context(target)));
        Assert.Equal(["attack 2"], attack.Attacks);
        Assert.Empty(f.Fight.Walks);
    }

    [GoldenFact]
    public async Task One_the_character_cannot_hurt_is_never_swung_at_in_the_line_or_at_arm_s_length()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var attack = new KeptAttack { StopsAtFirst = true };
        var target = Foe(1, new Point(112, 100));
        f.World.Monsters.AddRange([target, Foe(2, new Point(102, 100))]);
        f.Roles.Unhurt.Add(new UnitId(2));
        var context = f.Context(target);
        context.Session.Repositions = 4;
        Assert.Equal(TacticVerdict.End, (await new ClearLine(f.Monsters, Positioning(f), attack, f.Fight, f.Reporter, f.Clock).TryAsync(context)).Verdict);
        Assert.Equal(TacticResult.Pass, await new ArmsLengthAttacker(f.Monsters, attack, f.Clock).TryAsync(context));
        Assert.Empty(attack.Attacks);
    }

    // ---- NoDamageReposition ----

    [GoldenFact]
    public async Task Hurting_it_puts_the_fight_off_and_eight_casts_that_did_not_hurt_move_them()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var tactic = new NoDamageReposition(f.Monsters, f.Fight, f.Reporter, f.Clock);
        var target = Foe(1, new Point(110, 100), life: 26_000);
        var context = f.Context(target);
        context.Session.Deadline = f.Now.AddSeconds(2);
        Assert.Equal(TacticResult.Pass, (await tactic.TryAsync(context)));
        Assert.Equal(target.LifePercent, context.Session.LastLife);
        Assert.Equal(f.Now.AddSeconds(6), context.Session.Deadline);
        context.Session.CastsWithoutDamage = 8;
        Assert.Equal(TacticResult.Handled, (await tactic.TryAsync(context)));
        Assert.Equal(0, context.Session.CastsWithoutDamage);
        Assert.Single(f.Fight.Walks);
        Assert.Contains("to another spot: their casts are not hurting the Zombie", f.Reporter.Told);
    }

    [Theory]
    [InlineData(18, 40, false, true)] // (a fire immune Fallen Shaman under a fire Druid's Arctic Blast, run4074 08:34:44)
    [InlineData(18, 40, true, false)] // (one with a name has to fall)
    [InlineData(50, 40, false, false)]
    [InlineData(0, 5, false, false)] // (too soon to tell)
    public void A_fight_goes_nowhere_when_its_pace_leaves_minutes_to_go(int taken, int seconds, bool hasToFall, bool nowhere)
    {
        var started = new DateTime(2026, 12, 25, 8, 34, 44, DateTimeKind.Utc);
        var session = new FightSession(new UnitId(1), null, "FallenShaman", started, started.AddSeconds(30)) { StartLife = 100, HasToFall = hasToFall };
        Assert.Equal(nowhere, session.GoesNowhere(100 - taken, started.AddSeconds(seconds)));
    }

    // (Blood Raven behind a tombstone, Fissure's cracks missing it and Firestorm stopped by the stone: run4074 08:31:50, 25 December 2026.)
    [GoldenFact]
    public async Task With_the_ground_between_stopping_an_attack_three_useless_casts_move_them_to_where_it_is_open()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var target = Foe(1, new Point(110, 100), life: 26_000);
        var tactic = new NoDamageReposition(f.Monsters, f.Fight, f.Reporter, f.Clock) { GroundStops = (_, _, from) => from.Y < 104 };
        var context = f.Context(target);
        context.Session.LastLife = target.LifePercent ?? 100;
        context.Session.CastsWithoutDamage = 2;
        Assert.Equal(TacticResult.Pass, await tactic.TryAsync(context));
        context.Session.CastsWithoutDamage = 3;
        Assert.Equal(TacticResult.Handled, await tactic.TryAsync(context));
        Assert.True(Assert.Single(f.Fight.Walks).Y >= 104);
        // Nothing on the ground in the way: only after eight.
        var open = new NoDamageReposition(f.Monsters, f.Fight, f.Reporter, f.Clock) { GroundStops = (_, _, _) => false };
        context.Session.CastsWithoutDamage = 3;
        Assert.Equal(TacticResult.Pass, await open.TryAsync(context));
    }

    // ---- CasterMeleeGiveUp ----

    [Theory]
    [InlineData(false, "gave up")] // nothing of theirs hurts it
    [InlineData(true, "not from here")] // hammers that a wall ends: only the spot
    public async Task Past_normal_the_staff_is_not_taken_among_others(bool hurts, string outcome)
    {
        var f = new Fixture();
        var attack = new KeptAttack { MeleesAll = true, Hurts = hurts };
        var tactic = new CasterMeleeGiveUp(f.Monsters, attack, f.Roles);
        var target = Foe(1, new Point(105, 100));
        f.World.Monsters.AddRange([target, Foe(2, new Point(108, 100)), Foe(3, new Point(108, 104))]);
        Assert.Equal(TacticResult.Pass, (await tactic.TryAsync(f.Context(target))));
        f.Roles.KnownAct = new GeneratedAct { Difficulty = Difficulty.Nightmare, Levels = f.Roles.KnownAct!.Levels };
        Assert.Equal(TacticResult.End(outcome), (await tactic.TryAsync(f.Context(target))));
        f.World.Monsters.RemoveAt(2);
        Assert.Equal(TacticResult.Pass, (await tactic.TryAsync(f.Context(target))));
        // With one other about, or none: only what the staff hits now and then.
        Assert.Equal(TacticResult.Pass, await new CasterMeleeGiveUp(f.Monsters, attack, f.Roles) { ChanceToHit = (_, _) => 0.6 }.TryAsync(f.Context(target)));
        Assert.Equal(TacticResult.End(outcome), await new CasterMeleeGiveUp(f.Monsters, attack, f.Roles) { ChanceToHit = (_, _) => 0.06 }.TryAsync(f.Context(target)));
    }

    // (Every fight with Ismail Vilehand was over within the tick, the potion at work: run4582 09:47:29-09:48:27, 31 December 2026.)
    [Theory]
    [InlineData(true, 0, true)]
    [InlineData(true, 3, false)] // the mana is there: a wall, not the mana
    [InlineData(false, 0, false)] // nothing at work to wait for
    public async Task A_mana_potion_at_work_is_waited_for_and_the_fight_goes_on(bool drunk, int casts, bool waits)
    {
        var f = new Fixture();
        f.Roles.KnownAct = new GeneratedAct { Difficulty = Difficulty.Hell, Levels = f.Roles.KnownAct!.Levels };
        if (drunk)
            f.Roles.Character = f.Roles.Character with { States = [StateId.ManaPotion] };
        var target = Foe(1, new Point(102, 100));
        f.World.Monsters.Add(target);
        var tactic = new CasterMeleeGiveUp(f.Monsters, new KeptAttack { MeleesAll = true, Hurts = true }, f.Roles)
        {
            ChanceToHit = (_, _) => 0.04, CastsLeft = (_, _) => casts, Clock = f.Clock,
        };
        Assert.Equal(waits ? TacticResult.Handled : TacticResult.End(FightEngine.NotFromHere), await tactic.TryAsync(f.Context(target)));
    }

    // ---- SkillTableAttack, SorceressMeteorTactics ----

    [GoldenFact]
    public void The_table_s_strongest_skill_with_points_is_chosen_and_a_resisted_one_is_not()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
                f.Roles.Character = f.Roles.Character with
        {
            // (Stage 69, step 10: the casts' mana is the real SkillMana's over the game's skills: the mana for them.)
            Stats = new StatList([new Stat(StatId.Life, 100), new Stat(StatId.MaxLife, 100), new Stat(StatId.Level, 8), new Stat(StatId.Mana, 1000)]),
            Skills = new Dictionary<SkillId, SkillPoints> { [SkillId.FireBolt] = new(10, 0, 0), [SkillId.FireBall] = new(5, 0, 0) }.ToFrozenDictionary(),
        };
        var (attack, _) = AttackOf(f);
        Assert.Equal(SkillId.FireBall, attack.Choose(f.Roles.Character, Foe(1, new Point(110, 100), type: MonsterType.Champion)));
        Assert.True(attack.StopsAtFirstHit(f.Roles.Character));
        Assert.Equal(StatId.FireResist, attack.ResistanceAgainst(f.Roles.Character));
        // Immune to fire: no skill of theirs hurts it, the staff.
        var immune = Foe(2, new Point(110, 100), type: MonsterType.Champion) with
        {
            Stats = new StatList([new Stat(StatId.Life, 100), new Stat(StatId.FireResist, 100)]),
        };
        Assert.Null(attack.Choose(f.Roles.Character, immune));
        Assert.False(attack.CanHurt(f.Roles.Character, immune));
        Assert.True(attack.Melees(f.Roles.Character, immune));
        Assert.Equal([SkillId.FrozenOrb, SkillId.Blizzard, SkillId.Meteor], SkillTableAttack.AttackSkillsOf(CharacterClass.Sorceress).Take(3));
        // (Stage 46: the Barbarian has their War Cry Barbarian's table; a class still without a build has none.)
        Assert.Equal([SkillId.WarCry, SkillId.Bash], SkillTableAttack.AttackSkillsOf(CharacterClass.Barbarian));
        // (Stage 48: the Druid has their Wind Druid's; stage 49: the Assassin their Trap Assassin's; stage 50: the Warlock theirs
        // Abyss Warlock's; a class the library has no name for none.)
        Assert.Equal([SkillId.Firestorm, SkillId.MoltenBoulder], SkillTableAttack.AttackSkillsOf(CharacterClass.Druid));
        Assert.Equal([SkillId.FireBlast], SkillTableAttack.AttackSkillsOf(CharacterClass.Assassin));
        Assert.Equal([SkillId.MiasmaBolt], SkillTableAttack.AttackSkillsOf(CharacterClass.Warlock));
        Assert.Empty(SkillTableAttack.AttackSkillsOf((CharacterClass)8));
    }

    [GoldenFact]
    public void A_weak_monster_gets_the_cheapest_skill_but_not_one_it_resists()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.Roles.Character = f.Roles.Character with
        {
            Stats = new StatList([new Stat(StatId.Life, 100), new Stat(StatId.MaxLife, 100), new Stat(StatId.Level, 58), new Stat(StatId.Mana, 1000)]),
            Skills = new Dictionary<SkillId, SkillPoints> { [SkillId.FireBolt] = new(14, 0, 0), [SkillId.FireBall] = new(20, 0, 0) }.ToFrozenDictionary(),
        };
        var (attack, _) = AttackOf(f);
        Monster Weak(int fireResist) => Foe(1, new Point(110, 100)) with
        {
            Stats = new StatList([new Stat(StatId.Life, 100), new Stat(StatId.FireResist, fireResist)]),
        };
        Assert.Equal(SkillId.FireBolt, attack.Choose(f.Roles.Character, Weak(50)));
        // (Nightmare's Burning Dead: 75%.)
        Assert.Equal(SkillId.FireBall, attack.Choose(f.Roles.Character, Weak(75)));
    }

    // (Stage 49: the trap Assassin.)
    [GoldenFact]
    public void A_trap_is_never_cast_in_a_burst_fire_blast_is_thrown_beside_it_and_the_traps_judge_what_the_character_hurts()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
                f.Roles.Character = f.Roles.Character with
        {
            // (Stage 69, step 10: the casts' mana is the real SkillMana's over the game's skills: the mana for them.)
            Stats = new StatList([new Stat(StatId.Life, 100), new Stat(StatId.MaxLife, 100), new Stat(StatId.Level, 8), new Stat(StatId.Mana, 1000)]),
            Class = CharacterClass.Assassin,
            Skills = new Dictionary<SkillId, SkillPoints> { [SkillId.WakeOfFire] = new(8, 0, 0), [SkillId.FireBlast] = new(5, 0, 0) }.ToFrozenDictionary(),
        };
        var (attack, _) = AttackOf(f);
        var foe = Foe(1, new Point(110, 100), type: MonsterType.Champion);
        // Wake of Fire has the most points, but a trap is LayTraps' to lay: Fire Blast is thrown.
        Assert.Equal(SkillId.FireBlast, attack.Choose(f.Roles.Character, foe));
        Assert.Equal(StatId.FireResist, attack.ResistanceAgainst(f.Roles.Character));
        // A fire immune: neither hurts it.
        var fireImmune = foe with { Stats = new StatList([new Stat(StatId.Life, 100), new Stat(StatId.FireResist, 100)]) };
        Assert.False(attack.CanHurt(f.Roles.Character, fireImmune));
        // After the respec, only sentries: nothing to throw (their claws), and they judge what the character hurts.
        f.Roles.Character = f.Roles.Character with
        {
            Skills = new Dictionary<SkillId, SkillPoints> { [SkillId.LightningSentry] = new(15, 0, 0), [SkillId.ChargedBoltSentry] = new(9, 0, 0) }.ToFrozenDictionary(),
        };
        Assert.Null(attack.Choose(f.Roles.Character, foe));
        Assert.True(attack.CanHurt(f.Roles.Character, fireImmune));
        // Their trap is their attack, no swing: a monster it hurts is not left alone (run4094 13:40:01, 25 December 2026), one immune to it is.
        Assert.False(attack.Melees(f.Roles.Character, foe));
        Assert.True(attack.Melees(f.Roles.Character, foe with { Stats = new StatList([new Stat(StatId.Life, 100), new Stat(StatId.LightningResist, 100)]) }));
        Assert.True(attack.Melees(f.Roles.Character with { Stats = new StatList([new Stat(StatId.Life, 100), new Stat(StatId.Level, 30), new Stat(StatId.Mana, 1)]) }, foe));
        Assert.False(attack.CanHurt(f.Roles.Character, foe with { Stats = new StatList([new Stat(StatId.Life, 100), new Stat(StatId.LightningResist, 100)]) }));
    }

    // (Stage 50: the Abyss Warlock.)
    [GoldenFact]
    public async Task Abyss_is_cast_once_then_miasma_chains_while_it_cools_down_and_a_magic_immune_is_not_hurt()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
                f.Roles.Character = f.Roles.Character with
        {
            // (Stage 69, step 10: the casts' mana is the real SkillMana's over the game's skills: the mana for them.)
            Stats = new StatList([new Stat(StatId.Life, 100), new Stat(StatId.MaxLife, 100), new Stat(StatId.Level, 8), new Stat(StatId.Mana, 1000)]),
            Class = CharacterClass.Warlock,
            Skills = new Dictionary<SkillId, SkillPoints>
            {
                [SkillId.MiasmaBolt] = new(11, 0, 0), [SkillId.MiasmaChains] = new(20, 0, 0), [SkillId.Abyss] = new(10, 0, 0),
            }.ToFrozenDictionary(),
        };
        var (attack, input) = AttackOf(f);
        var foe = Foe(1, new Point(110, 100), type: MonsterType.Champion);
        f.World.Monsters.Add(foe);
        Assert.Equal(SkillId.Abyss, attack.Choose(f.Roles.Character, foe));
        Assert.Equal(StatId.MagicResist, attack.ResistanceAgainst(f.Roles.Character));
        // One cast, not a burst: the clicks after it would do nothing while it cools down.
        // (The first click is lost, the cast before not over yet: clicked on until their mana says it went.)
        input.OnCast = () => f.Roles.Character = input.RightClicks < 2 ? f.Roles.Character
            : f.Roles.Character with { Stats = new StatList([new Stat(StatId.Life, 100), new Stat(StatId.MaxLife, 100), new Stat(StatId.Level, 8), new Stat(StatId.Mana, 900)]) };
        await attack.AttackAsync(f.Roles.Character, foe);
        Assert.Equal(2, input.RightClicks);
        // Cooling down: Miasma Chains; 1.2 s after the cast, Abyss again.
        Assert.Equal(SkillId.MiasmaChains, attack.Choose(f.Roles.Character, foe));
        f.Clock.Fake.Advance(TimeSpan.FromMilliseconds(1200));
        Assert.Equal(SkillId.Abyss, attack.Choose(f.Roles.Character, foe));
        // A magic immune: nothing of theirs hurts it.
        var immune = foe with { Stats = new StatList([new Stat(StatId.Life, 100), new Stat(StatId.MagicResist, 100)]) };
        Assert.False(attack.CanHurt(f.Roles.Character, immune));
        Assert.Null(attack.Choose(f.Roles.Character, immune));
    }

    [GoldenFact]
    public void Meteor_goes_at_one_alone_when_nothing_else_of_theirs_hurts_it()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.Roles.Character = f.Roles.Character with
        {
            Skills = new Dictionary<SkillId, SkillPoints> { [SkillId.Meteor] = new(2, 0, 0), [SkillId.GlacialSpike] = new(20, 0, 0) }.ToFrozenDictionary(),
            RightSkill = SkillId.Meteor, Stats = new StatList([new Stat(StatId.Life, 100), new Stat(StatId.MaxLife, 100), new Stat(StatId.Level, 62), new Stat(StatId.Mana, 300)]),
        };
        var (attack, _) = AttackOf(f);
        var trap = Foe(1, new Point(110, 100)) with { Stats = new StatList([new Stat(StatId.Life, 100), new Stat(StatId.ColdResist, 100)]) };
        f.World.Monsters.Add(trap);
        attack.Motion.Read([trap]);
        Assert.Equal(SkillId.Meteor, attack.Choose(f.Roles.Character, trap));
        f.Clock.Fake.Advance(TimeSpan.FromSeconds(2.5));
        Assert.Equal(SkillId.Meteor, attack.Choose(f.Roles.Character, trap));
        // On the walk: where it will be when it falls, and at arm's length of the character at the nearest.
        var fall = SkillCooldowns.FallOf(SkillId.Meteor);
        Assert.Null(attack.FallsAhead(f.Roles.Character, trap, fall));
        var walks = trap with { Id = new UnitId(2), Position = new Point(120, 100) };
        attack.Motion.Read([walks]);
        f.Clock.Fake.Advance(TimeSpan.FromMilliseconds(500));
        walks = walks with { Position = new Point(119, 100) };
        attack.Motion.Read([walks]);
        Assert.Equal(SkillId.Meteor, attack.Choose(f.Roles.Character, walks));
        Assert.True(attack.FallsAhead(f.Roles.Character, walks, fall) is { Y: 100, X: >= 112 and <= 115 }, $"{attack.FallsAhead(f.Roles.Character, walks, fall)}");
        Assert.Equal(new Point(102, 100), attack.FallsAhead(f.Roles.Character, walks, TimeSpan.FromSeconds(30)));
        // One that cold does hurt gets the cold.
        Assert.NotEqual(SkillId.Meteor, attack.Choose(f.Roles.Character with { RightSkill = SkillId.GlacialSpike }, trap with { Stats = new StatList([new Stat(StatId.Life, 100)]) }));
    }

    [Fact]
    public async Task Meteor_is_held_back_at_one_on_the_move_and_cast_at_a_pack_where_the_character_lands()
    {
        var f = new Fixture();
                f.Roles.Character = f.Roles.Character with
        {
            Skills = new Dictionary<SkillId, SkillPoints> { [SkillId.Meteor] = new(12, 0, 0) }.ToFrozenDictionary(),
            RightSkill = SkillId.Meteor,
        };
        var (attack, input) = AttackOf(f);
        var meteors = Assert.IsType<SorceressMeteorTactics>(attack.Tactics);
        var lone = Foe(1, new Point(110, 100));
        f.World.Monsters.Add(lone);
        Assert.False(meteors.Allows(SkillId.Meteor, lone));
        Assert.True(meteors.Allows(SkillId.FireBall, lone));
        // A pack of three standing still for 0.4 s: it fits.
        f.World.Monsters.AddRange([Foe(2, new Point(111, 100)), Foe(3, new Point(110, 101))]);
        Assert.False(meteors.MeteorFits(lone));
        f.Clock.Fake.Advance(TimeSpan.FromMilliseconds(500));
        Assert.True(meteors.MeteorFits(lone));
        // At a pack where the character lands (the walk's opener), with the points for it.
        Assert.True((await meteors.OpenOnPackAsync(f.Roles.Character, new Point(120, 100))));
        Assert.Equal(1, input.RightClicks);
        f.Roles.Character = f.Roles.Character with { Skills = new Dictionary<SkillId, SkillPoints> { [SkillId.Meteor] = new(3, 0, 0) }.ToFrozenDictionary() };
        Assert.False((await meteors.OpenOnPackAsync(f.Roles.Character, new Point(120, 100))));
        Assert.False((await new NoPackOpener().OpenOnPackAsync(f.Roles.Character, new Point(120, 100))));
    }

    [Fact]
    public void A_flinch_is_noted_and_counts_for_two_seconds()
    {
        var f = new Fixture();
        var watch = new FlinchWatch(f.Clock.Time);
        Assert.False(watch.FlinchedLately(f.Roles.Character));
        Assert.True(watch.FlinchedLately(f.Roles.Character with { Mode = 4 }));
        f.Clock.Fake.Advance(TimeSpan.FromSeconds(1.5));
        Assert.True(watch.FlinchedLately(f.Roles.Character));
        f.Clock.Fake.Advance(TimeSpan.FromSeconds(1));
        Assert.False(watch.FlinchedLately(f.Roles.Character));
    }

    // ---- BossFighter ----

    [Fact]
    public void Of_those_about_a_boss_with_no_shot_at_it_the_nearest_in_sight_is_fought_first()
    {
        var here = new Point(100, 100);
        var wall = Walled(Enumerable.Range(90, 21).Select(y => new Point(105, y)));
        Monster behind = Foe(1, new Point(108, 100)), inSight = Foe(2, new Point(89, 100)), further = Foe(3, new Point(80, 100));
        Assert.Equal(inSight.Id, PlainBossTactic.FirstOfThoseAbout(here, wall, [behind, further, inSight])?.Id);
        Assert.Equal(behind.Id, PlainBossTactic.FirstOfThoseAbout(here, wall, [behind])?.Id);
        Assert.Equal(behind.Id, PlainBossTactic.FirstOfThoseAbout(here, Walled([]), [behind, further, inSight])?.Id);
    }

    // (Fetched for Hephasto with eight Urdars about, the mercenary was dead in 7 s: run4485 02:51:19, 30 December 2026.)
    [Theory]
    [InlineData(2, false)]
    [InlineData(3, true)]
    public void The_mercenary_is_not_fetched_for_a_boss_while_its_pack_stands_about(int guards, bool pack)
    {
        var f = new Fixture();
        f.World.Monsters.Add(Foe(1, new Point(110, 100), MonsterId.Hephasto, MonsterType.SuperUnique));
        for (var i = 0; i < guards; i++)
            f.World.Monsters.Add(Foe((uint)(2 + i), new Point(112, 100 + i), MonsterId.Urdar));
        Assert.Equal(pack, new BossFighter(f.Roles.Heart, []) { Monsters = f.Monsters }.PackAbout(m => m.Class == MonsterId.Hephasto));
        Assert.False(new BossFighter(f.Roles.Heart, []).PackAbout(m => m.Class == MonsterId.Hephasto));
    }

    [Fact]
    public async Task A_boss_is_fought_by_the_highest_tactic_that_can_be_used()
    {
        var f = new Fixture();
        var asked = new List<string>();
        var plain = new BossStub("plain", 0, true, asked);
        var portal = new BossStub("portal", 10, false, asked);
        var fighter = new BossFighter(f.Roles.Heart, [plain, portal]);
        Assert.Equal<IBossTactic>([portal, plain], fighter.Tactics);
        Assert.True((await fighter.FightAsync(m => m.Class == MonsterId.Andariel, "Andariel")));
        Assert.Equal(["plain"], asked);
        // Ready first, unless the fight is on already.
        var readied = new Readied();
        foreach (var atOnce in new[] { false, true })
            Assert.True(await new BossFighter(f.Roles.Heart, [plain], readied) { AtOnce = () => atOnce }.FightAsync(m => m.Class == MonsterId.Andariel, "Andariel"));
        Assert.Equal(1, readied.Times);
        // In an act boss's level, the town portal first.
        var real = new PortalFirstBossTactic(f.Reader, f.Monsters, f.Roles.Heart, f.Roles, RecordingBus.Over(f.Roles), f.Fight.Proof, Uninitialized<TownPortalService>(),
            new HashSet<AreaId> { AreaId.CatacombsLevel4 }, f.Clock);
        Assert.False(real.CanUse(new BossContext(_ => true, "Andariel", f.Roles.Character)));
        Assert.True(real.CanUse(new BossContext(_ => true, "Andariel", f.Roles.Character with { Area = AreaId.CatacombsLevel4 })));
        // Told where portals stand, before every boss (Radament at 77 %, the pack round them dead, and the game left: run4327 08:24:20).
        var any = new PortalFirstBossTactic(f.Reader, f.Monsters, f.Roles.Heart, f.Roles, RecordingBus.Over(f.Roles), f.Fight.Proof, Uninitialized<TownPortalService>(),
            new HashSet<AreaId>(), f.Clock) { Tracker = new PortalTracker() };
        Assert.True(any.CanUse(new BossContext(_ => true, "Radament", f.Roles.Character with { Area = AreaId.SewersLevel3Act2 })));
        // (But for the Ancients, whom a portal turns to stone: run4410 07:37:11, 29 December 2026.)
        Assert.False(any.CanUse(new BossContext(_ => true, "Talic", f.Roles.Character with { Area = AreaId.ArreatSummit })));
        Assert.True(real.Priority > new PlainBossTactic(f.Reader, f.Monsters, f.Roles.Heart, f.Roles, RecordingBus.Over(f.Roles), f.Fight.Proof, f.Clock).Priority);
    }

    private sealed class Readied : IBuffStrategy
    {
        public int Times { get; private set; }

        public bool Wants(MainPlayer player) => true;

        public Task KeepUpAsync(BuffMoment moment, CancellationToken cancellationToken = default)
        {
            Times++;
            return Task.CompletedTask;
        }
    }

    // (Bone Armor's click lost in the cast before it, 58 times in 30 runs; 23 December 2026.)
    [Fact]
    public async Task A_cast_waits_for_the_one_before_it_to_be_over()
    {
        var f = new Fixture();
        var modes = new Queue<uint>([10, 10, 1]);
        var left = -1;
        var clicks = new Clicks { OnCast = () => left = modes.Count };
        var cast = new SkillCast(new AnyKey(), new FakeAim(), new FakeTargeter(), AttackRoles.Keys(), clicks, f.Clock)
        {
            Character = () => f.Roles.Character with { Mode = modes.Dequeue() },
        };
        Assert.True(await cast.AtSelfAsync(f.Roles.Character, SkillId.BoneArmor, "a test"));
        Assert.Equal(0, left);
    }

    [Fact]
    public async Task A_boss_close_is_fought_until_dead_and_an_immune_one_is_left_for_another_game()
    {
        var f = new Fixture();
        var fights = new List<UnitId>();
        f.Roles.OnFight = (id, seconds) =>
        {
            fights.Add(id);
            Assert.Equal(120, seconds);
            f.World.Monsters[0] = f.World.Monsters[0] with { Stats = new StatList([new Stat(StatId.Life, 0)]) };
        };
        var plain = new PlainBossTactic(f.Reader, f.Monsters, f.Roles.Heart, f.Roles, RecordingBus.Over(f.Roles), f.Fight.Proof, f.Clock);
        f.World.Monsters.Add(Foe(1, new Point(110, 100), kind: MonsterId.Andariel, type: MonsterType.SuperUnique, life: 32_768));
        Assert.True((await plain.FightAsync(new BossContext(m => m.Class == MonsterId.Andariel, "Andariel", f.Roles.Character))));
        Assert.Equal([new UnitId(1)], fights);
        Assert.Equal(["Andariel found"], f.Fight.Proofs);
        // Immune to every skill the character has: not fought, and a new game for other modifiers.
        f.World.Monsters[0] = Foe(2, new Point(110, 100), kind: MonsterId.Andariel, type: MonsterType.Unique, life: 32_768) with { Mods = [9] };
        f.Roles.UnhurtByRoll.Add(new UnitId(2));
        await Assert.ThrowsAsync<TooDangerousException>(() => plain.FightAsync(new BossContext(m => m.Class == MonsterId.Andariel, "Andariel", f.Roles.Character)));
        Assert.Equal([new UnitId(1)], fights);
        Assert.Contains("Andariel immune", f.Fight.Proofs);
        // As good as immune by this game's roll: the same.
        f.Roles.UnhurtByRoll.Clear();
        var scratched = new PlainBossTactic(f.Reader, f.Monsters, f.Roles.Heart, f.Roles, RecordingBus.Over(f.Roles), f.Fight.Proof, f.Clock) { BeyondThisGame = (_, m) => m.Id == new UnitId(2) };
        await Assert.ThrowsAsync<TooDangerousException>(() => scratched.FightAsync(new BossContext(m => m.Class == MonsterId.Andariel, "Andariel", f.Roles.Character)));
        Assert.Equal([new UnitId(1)], fights);
    }

    [Fact]
    // (The Grand Vizier of Chaos, fire enchanted in every game: a new game would bring them back the same.)
    public async Task A_boss_immune_to_them_in_every_game_is_not_left_for_another_game()
    {
        var f = new Fixture();
        var plain = new PlainBossTactic(f.Reader, f.Monsters, f.Roles.Heart, f.Roles, RecordingBus.Over(f.Roles), f.Fight.Proof, f.Clock);
        f.World.Monsters.Add(Foe(2, new Point(110, 100), kind: MonsterId.Andariel, type: MonsterType.SuperUnique, life: 32_768));
        f.Roles.Unhurt.Add(new UnitId(2));
        Assert.False(await plain.FightAsync(new BossContext(m => m.Class == MonsterId.Andariel, "Andariel", f.Roles.Character)));
        Assert.Contains("Andariel immune", f.Fight.Proofs);
    }

    // The Grand Vizier of Chaos, immune to a Fire Sorceress in every game: their mercenary's to kill, their guards theirs.
    [GoldenFact]
    public async Task A_boss_immune_to_them_is_killed_by_their_mercenary_while_the_character_stays_near_and_fights_the_guards()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var fights = new List<uint>();
        f.Roles.OnFight = (id, _) =>
        {
            fights.Add(id.Value);
            f.World.Monsters.RemoveAll(m => m.Id == id);
        };
        f.World.Monsters.Add(Foe(1, new Point(112, 100), kind: MonsterId.Andariel, type: MonsterType.SuperUnique, life: 32_768));
        f.World.Monsters.Add(Foe(2, new Point(110, 104)));
        f.World.Monsters.Add(Foe(3, new Point(110, 100), kind: MonsterId.Guard, life: 32_768));
        f.Roles.Unhurt.Add(new UnitId(1));
        // (A hundredth of their life a wait, as the mercenary strikes them.)
        f.Clock.OnWait = () =>
        {
            if (f.Clock.Waits[^1] == "MercenaryBossFight.StayNear" && f.World.Monsters.FindIndex(m => m.Id.Value == 1) is >= 0 and var at)
                f.World.Monsters[at] = f.World.Monsters[at] with { Stats = new StatList([new Stat(StatId.Life, Math.Max(0, f.World.Monsters[at].GetStat(StatId.Life)!.Value - 328))]) };
        };
        Assert.True(await ByMercenary(f).FightAsync(new BossContext(m => m.Id.Value == 1, "Grand Vizier of Chaos", f.Roles.Character)));
        Assert.Equal([2u], fights);
        Assert.DoesNotContain(f.Fight.Proofs, p => p.Contains("immune", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_boss_immune_to_them_is_left_when_their_mercenary_dies_or_takes_nothing_off_it()
    {
        var f = new Fixture();
        f.World.Monsters.Add(Foe(1, new Point(112, 100), kind: MonsterId.Andariel, type: MonsterType.Unique, life: 32_768) with { Mods = [9] });
        f.World.Monsters.Add(Foe(3, new Point(110, 100), kind: MonsterId.Guard, life: 32_768));
        f.Roles.UnhurtByRoll.Add(new UnitId(1));
        var boss = new BossContext(m => m.Id.Value == 1, "Grand Vizier of Chaos", f.Roles.Character);
        var started = f.Now;
        await Assert.ThrowsAsync<TooDangerousException>(() => ByMercenary(f).FightAsync(boss));
        Assert.InRange((f.Now - started).TotalSeconds, 60, 70);
        // Dead: at once.
        f.World.Monsters[1] = f.World.Monsters[1] with { Stats = new StatList([new Stat(StatId.Life, 0)]) };
        started = f.Now;
        await Assert.ThrowsAsync<TooDangerousException>(() => ByMercenary(f).FightAsync(boss));
        Assert.True(f.Now - started < TimeSpan.FromSeconds(1));
    }

    // (The Infector of Souls at 29 % as the mercenary died, and the game left with two of Diablo's seal bosses dealt with: run4066 06:28:33, 25 December 2026.)
    [Theory]
    [InlineData(29, false)]
    [InlineData(100, true)]
    public async Task A_boss_their_mercenary_died_of_is_finished_with_them_back_when_it_lost_life(int left, bool newGame)
    {
        var f = new Fixture();
        f.World.Monsters.Add(Foe(1, new Point(112, 100), kind: MonsterId.Andariel, type: MonsterType.Unique, life: 32_768) with { Mods = [9] });
        f.World.Monsters.Add(Foe(3, new Point(110, 100), kind: MonsterId.Guard, life: 32_768));
        f.Roles.UnhurtByRoll.Add(new UnitId(1));
        var started = f.Now;
        f.Clock.OnWait = () =>
        {
            if (f.Now - started < TimeSpan.FromSeconds(3))
                return;
            f.World.Monsters[0] = f.World.Monsters[0] with { Stats = new StatList([new Stat(StatId.Life, 32_768 * left / 100)]) };
            f.World.Monsters[1] = f.World.Monsters[1] with { Stats = new StatList([new Stat(StatId.Life, 0)]) };
        };
        var fight = ByMercenary(f).FightAsync(new BossContext(m => m.Id.Value == 1, "the Infector of Souls", f.Roles.Character));
        if (newGame)
            await Assert.ThrowsAsync<TooDangerousException>(() => fight);
        else
            Assert.False(await fight);
    }

    [Fact]
    public async Task Their_mercenary_a_moment_behind_them_is_not_taken_for_dead_but_gone_for_good_they_are()
    {
        var f = new Fixture();
        f.World.Monsters.Add(Foe(1, new Point(112, 100), kind: MonsterId.Andariel, type: MonsterType.Unique, life: 32_768) with { Mods = [9] });
        var mercenary = Foe(3, new Point(110, 100), kind: MonsterId.Guard, life: 32_768);
        f.Roles.UnhurtByRoll.Add(new UnitId(1));
        var boss = new BossContext(m => m.Id.Value == 1, "Grand Vizier of Chaos", f.Roles.Character);
        var started = f.Now;
        // (The character hopped out of the guards: they stand beside them again 1.5 s later, and kills.)
        f.Clock.OnWait = () =>
        {
            if (f.Now - started > TimeSpan.FromSeconds(1.5) && !f.World.Monsters.Contains(mercenary))
                f.World.Monsters.Add(mercenary);
            if (f.Now - started > TimeSpan.FromSeconds(3))
                f.World.Monsters[0] = f.World.Monsters[0] with { Stats = new StatList([new Stat(StatId.Life, 0)]) };
        };
        Assert.True(await ByMercenary(f).FightAsync(boss));

        f.Clock.OnWait = null;
        f.World.Monsters.Clear();
        f.World.Monsters.Add(Foe(1, new Point(112, 100), kind: MonsterId.Andariel, type: MonsterType.Unique, life: 32_768) with { Mods = [9] });
        started = f.Now;
        await Assert.ThrowsAsync<TooDangerousException>(() => ByMercenary(f).FightAsync(boss));
        Assert.InRange((f.Now - started).TotalSeconds, 2.9, 4);
    }

    // The Infector of Souls's Venom Lords, immune like them: the character stood among ten of them, 11 from them, and died of it.
    [Fact]
    public async Task The_character_gets_off_the_boss_s_guards_when_nothing_of_theirs_hurts_them_either()
    {
        var f = new Fixture();
        f.World.Monsters.Add(Foe(1, new Point(88, 100), kind: MonsterId.Andariel, type: MonsterType.SuperUnique, life: 32_768));
        f.World.Monsters.Add(Foe(3, new Point(90, 100), kind: MonsterId.Guard, life: 32_768));
        f.Roles.Unhurt.Add(new UnitId(1));
        for (var i = 0u; i < 4; i++)
        {
            f.World.Monsters.Add(Foe(10 + i, new Point(98, 97 + (int)(2 * i)), life: 32_768));
            f.Roles.Unhurt.Add(new UnitId(10 + i));
        }

        var walks = new Lands(f.Roles);
        var fight = new MercenaryBossFight(f.Reader, f.Monsters, f.Roles.Heart, f.Roles, RecordingBus.Over(f.Roles, walks), CharacterProfileProvider.Default, f.Reporter, f.Clock);
        f.Clock.OnWait = () => f.World.Monsters.RemoveAll(m => m.Id.Value == 1);
        Assert.True(await fight.FightAsync(m => m.Id.Value == 1, "the Infector of Souls"));
        // (Then back towards them, as near as their guards let them.)
        var off = walks.To[0];
        Assert.All(f.World.Monsters.Where(m => m.Id.Value >= 10), m => Assert.True(m.Position.DistanceTo(off) >= OutOfThePack.Clear));
    }

    // (The Countess left to one who had died at Baal: run4305 04:05:05, 28 December 2026.)
    [Theory]
    [InlineData(true, false)]
    [InlineData(null, true)]
    [InlineData(false, true)]
    public void No_boss_is_left_to_a_mercenary_who_died_in_another_level(bool? dead, bool fights)
    {
        var f = new Fixture();
        var fight = new MercenaryBossFight(f.Reader, f.Monsters, f.Roles.Heart, f.Roles, RecordingBus.Over(f.Roles), CharacterProfileProvider.Default, f.Reporter, f.Clock) { Kept = new() { MercenaryDead = dead } };
        Assert.Equal(fights, fight.CanFight(f.Roles.Heart.Player()));
    }

    // (Off nine Doom Knights and straight back in among them, four times in 7 s, 90 % to 19 %: run4035 22:49:01, 24 December 2026.)
    [GoldenFact]
    public async Task The_character_does_not_go_back_in_among_the_guards_the_mercenary_fights()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.World.Monsters.Add(Foe(1, new Point(70, 100), kind: MonsterId.DoomKnight, life: 32_768));
        f.World.Monsters.Add(Foe(3, new Point(71, 100), kind: MonsterId.Guard, life: 32_768));
        f.Roles.Unhurt.Add(new UnitId(1));
        for (var i = 0u; i < 4; i++)
        {
            f.World.Monsters.Add(Foe(10 + i, new Point(71, 97 + (int)(2 * i)), kind: MonsterId.DoomKnight, life: 32_768));
            f.Roles.Unhurt.Add(new UnitId(10 + i));
        }

        var walks = new Lands(f.Roles);
        var fight = new MercenaryBossFight(f.Reader, f.Monsters, f.Roles.Heart, f.Roles, RecordingBus.Over(f.Roles, walks), CharacterProfileProvider.Default, f.Reporter, f.Clock) { Share = ShareOf(f).Share };
        var looks = 0;
        f.Clock.OnWait = () => _ = ++looks == 5 ? f.World.Monsters.RemoveAll(m => m.Id.Value == 1) : 0;
        Assert.True(await fight.FightAsync(m => m.Id.Value == 1, "DoomKnight by the seal"));
        var near = Assert.Single(walks.To); // (near the boss once, and stayed there)
        Assert.InRange(near.DistanceTo(new Point(70, 100)), MercenaryBossFight.Close, MercenaryBossFight.Far);
        Assert.All(f.World.Monsters.Where(m => m.Id.Value >= 10), m => Assert.True(m.Position.DistanceTo(near) > MercenaryBossFight.Close));
    }

    // The character is where the character was to go at once.
    // Fourteen Doom Knights about Lord De Seis's seal, immune to all of theirs: opened among them, the character was dead 4 s later (run4038 23:13:19).
    [Theory]
    [InlineData(14, true, true)]
    [InlineData(2, true, false)] // too few to be worth it
    [InlineData(14, false, false)] // no hop
    public async Task What_cannot_be_killed_about_a_seal_is_led_off_it(int about, bool blink, bool led)
    {
        var f = new Fixture();
        var seal = f.Roles.Character.Position;
        f.World.Monsters.AddRange(Enumerable.Range(0, about).Select(i => Foe((uint)i + 1, new Point(seal.X - 4 - i % 3, seal.Y - 7 + i), kind: MonsterId.DoomKnight)));
        f.Movement.Blink = blink;
        f.Movement.Landed = to => f.Roles.Character = f.Roles.Character with { Position = to };
        // They run after the character, 1 step at each look.
        f.Clock.OnWait = () =>
        {
            for (var i = 0; i < f.World.Monsters.Count; i++)
            {
                var (m, me) = (f.World.Monsters[i], f.Roles.Character.Position);
                if (m.Position.DistanceTo(me) > 2)
                    f.World.Monsters[i] = m with { Position = new Point(m.Position.X + Math.Sign(me.X - m.Position.X), m.Position.Y + Math.Sign(me.Y - m.Position.Y)) };
            }
        };
        var lead = new LeadOff(f.Monsters, f.Roles.Heart, f.Roles, f.Movement, f.Reporter, f.Clock, f.Lines);
        Assert.Equal(led, await lead.OffAsync(seal, "Seal"));
        if (!led)
        {
            Assert.Empty(f.Movement.Blinks);
            return;
        }

        Assert.True(f.Roles.Character.Position.DistanceTo(seal) <= 8, $"{f.Roles.Character.Position}");
        Assert.All(f.World.Monsters, m => Assert.True(m.Position.DistanceTo(seal) > 20, $"{m.Position}"));
    }

    // (Thresh Socket by the Crystalline Passage in Hell: 24 s for 13 % of its life, and the game left; run4248 11:40:06, 27 December 2026.)
    [Theory]
    [InlineData(true, ThreatGrade.Deadly, true, 0)] // led off, not fought
    [InlineData(true, ThreatGrade.Deadly, false, 0)] // it comes for one hop only and stays about it: taken all the same, a click away (run4250 12:09:16)
    [InlineData(false, ThreatGrade.Deadly, true, 4)] // no hop: fought
    [InlineData(true, ThreatGrade.Harmless, true, 4)] // a fight that costs nothing: fought
    public async Task What_guards_a_way_in_is_led_off_it_when_the_fight_is_deadly(bool blink, ThreatGrade fight, bool comes, int fights)
    {
        var f = new Fixture();
        var stairs = f.Roles.Character.Position;
        f.World.Monsters.Add(Foe(1, new Point(stairs.X - 4, stairs.Y - 6), kind: MonsterId.BloodBringer));
        f.Movement.Blink = blink;
        f.Movement.Landed = to => f.Roles.Character = f.Roles.Character with { Position = to };
        f.Clock.OnWait = () =>
        {
            var (m, me) = (f.World.Monsters[0], f.Roles.Character.Position);
            if ((comes || f.Movement.Blinks.Count == 0) && m.Position.DistanceTo(me) > 2)
                f.World.Monsters[0] = m with { Position = new Point(m.Position.X + Math.Sign(me.X - m.Position.X), m.Position.Y + Math.Sign(me.Y - m.Position.Y)) };
        };
        var (errands, fought) = (new WalkErrands(), 0);
        errands.OnFight = _ => fought++;
        var around = new AroundClearer(errands, f.Roles.Heart, new Lazy<IFieldUpkeep>(new MoveWorld()), f.Monsters, RecordingBus.Over(errands))
        {
            Engagement = new Engagement(new PassingAndFighting(ThreatGrade.Deadly, fight), f.Monsters, new FieldMode(), errands),
            LeadOff = new Lazy<LeadOff>(() => new LeadOff(f.Monsters, f.Roles.Heart, f.Roles, f.Movement, f.Reporter, f.Clock, f.Lines)),
        };
        // (From a hop off, as the character comes to it.)
        f.Roles.Character = f.Roles.Character with { Position = new Point(stairs.X + 16, stairs.Y) };
        await around.ClearWayInAsync(stairs);
        Assert.Equal(fights, fought);
        if (fights > 0)
            return;
        Assert.True(f.Roles.Character.Position.DistanceTo(stairs) <= 8, $"{f.Roles.Character.Position}");
        // Beside it by then: taken at once, neither led nor fought again.
        var hops = f.Movement.Blinks.Count;
        await around.ClearWayInAsync(stairs);
        Assert.Equal((0, hops), (fought, f.Movement.Blinks.Count));
    }

    private sealed class PassingAndFighting(ThreatGrade passing, ThreatGrade fighting) : IThreatAssessment
    {
        public ThreatReport Assess(MainPlayer character, Point spot, IReadOnlyCollection<Monster> monsters, ThreatStay stay) =>
            new(stay == ThreatStay.Passing ? passing : fighting, 1, 1, 1, "Thresh Socket");

        public AreaThreat AssessArea(MainPlayer character, AreaId area) => new(ThreatReport.None, ThreatReport.None);
    }

    // (Ten Doom Knights kept the mercenary off the Grand Vizier of Chaos until they were dead: run4049 01:48:39-01:49:05, 25 December 2026.)
    // (And come along each time, so that the character was back where it had stood, 28 off it: run4053 02:55:43, the same day.)
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Guards_nothing_hurts_are_led_off_the_boss_the_mercenary_fights(bool comesAlong)
    {
        var f = new Fixture();
        var at = new Point(f.Roles.Character.Position.X + 14, f.Roles.Character.Position.Y);
        f.World.Monsters.Add(Foe(1, at, kind: MonsterId.Andariel, type: MonsterType.SuperUnique, life: 32_768));
        f.World.Monsters.Add(Foe(3, new Point(at.X - 2, at.Y), kind: MonsterId.Guard, life: 32_768));
        f.World.Monsters.AddRange(Enumerable.Range(0, 8).Select(i => Foe((uint)i + 10, new Point(at.X + 2, at.Y - 4 + i), kind: MonsterId.DoomKnight, life: 32_768)));
        f.Roles.Unhurt.Add(new UnitId(1));
        f.Roles.Unhurt.UnionWith(Enumerable.Range(10, 8).Select(i => new UnitId((uint)i)));
        f.Movement.Landed = to => f.Roles.Character = f.Roles.Character with { Position = to };
        // The guards run after the character, 1 step at each look; the boss stays, and is dead once the character is back at it without them.
        var looks = 0;
        f.Clock.OnWait = () =>
        {
            var me = f.Roles.Character.Position;
            looks++;
            for (var i = 0; i < f.World.Monsters.Count; i++)
                if (f.World.Monsters[i] is var m && (m.Id.Value >= 10 || (comesAlong && m.Id.Value == 1 && looks % 3 == 0)) && m.Position.DistanceTo(me) > 2)
                    f.World.Monsters[i] = m with { Position = new Point(m.Position.X + Math.Sign(me.X - m.Position.X), m.Position.Y + Math.Sign(me.Y - m.Position.Y)) };
            at = f.World.Monsters.FirstOrDefault(m => m.Id.Value == 1)?.Position ?? at;
            if (f.Movement.Blinks.Count > 1 && me.DistanceTo(at) <= (comesAlong ? 12 : MercenaryBossFight.Far)
                && f.World.Monsters.Where(m => m.Id.Value >= 10).All(m => m.Position.DistanceTo(at) > MercenaryBossFight.Close))
                f.World.Monsters.RemoveAll(m => m.Id.Value == 1);
        };
        var fight = new MercenaryBossFight(f.Reader, f.Monsters, f.Roles.Heart, f.Roles, RecordingBus.Over(f.Roles, new Lands(f.Roles)), CharacterProfileProvider.Default, f.Reporter, f.Clock)
            { Lead = new LeadOff(f.Monsters, f.Roles.Heart, f.Roles, f.Movement, f.Reporter, f.Clock, f.Lines) };
        Assert.True(await fight.FightAsync(m => m.Id.Value == 1, "the Grand Vizier of Chaos"));
        Assert.True(f.Movement.Blinks.Count >= 2);
        // (Right beside it: the mercenary, who comes out beside the character, goes for the nearest; run4060 04:52:37-04:53:04, 25 December 2026.)
        if (!comesAlong)
            Assert.InRange(f.Movement.Blinks[^1].Point.DistanceTo(at), 2, 5);
        Assert.All(f.World.Monsters.Where(m => m.Id.Value >= 10), m => Assert.True(m.Position.DistanceTo(at) > MercenaryBossFight.Close, $"{m.Position}"));
    }

    // (The potions left in the bag, and 8 s of leading on behind a dead mercenary: run4061 05:22:21-05:22:51 and run4060 05:11:02-05:11:10, 25 December 2026.)
    [Fact]
    public async Task While_guards_are_led_off_the_belt_is_filled_and_it_ends_with_what_it_is_for()
    {
        var f = new Fixture();
        var seal = f.Roles.Character.Position;
        f.World.Monsters.AddRange(Enumerable.Range(0, 6).Select(i => Foe((uint)i + 1, new Point(seal.X - 4 - i % 3, seal.Y - 3 + i), kind: MonsterId.DoomKnight)));
        f.Movement.Landed = to => f.Roles.Character = f.Roles.Character with { Position = to };
        f.Clock.OnWait = () =>
        {
            var me = f.Roles.Character.Position;
            for (var i = 0; i < f.World.Monsters.Count; i++)
                if (f.World.Monsters[i] is var m && m.Position.DistanceTo(me) > 2)
                    f.World.Monsters[i] = m with { Position = new Point(m.Position.X + Math.Sign(me.X - m.Position.X), m.Position.Y + Math.Sign(me.Y - m.Position.Y)) };
        };
        var filled = 0;
        Assert.True(await new LeadOff(f.Monsters, f.Roles.Heart, f.Roles, f.Movement, f.Reporter, f.Clock, f.Lines).OffAsync(seal, "Seal", 1, CancellationToken.None,
            over: () => filled > 0, meanwhile: _ =>
            {
                Assert.All(f.World.Monsters, m => Assert.True(m.Position.DistanceTo(f.Roles.Character.Position) > 12));
                filled++;
                return Task.CompletedTask;
            }));
        Assert.Equal(1, filled);
        Assert.Single(f.Movement.Blinks);
        Assert.Contains(f.Lines.Lines, l => l.Contains("broken off"));
    }

    // (Off the guards a second after each landing beside the boss, at 94 % life, the mercenary along; and led about for 6 to 13 s a time: run4061 05:28:30-05:29:34, 25 December 2026.)
    [Theory]
    [InlineData(300, true)]
    [InlineData(30, false)] // little life left: not in among them
    public async Task Off_the_boss_among_its_guards_the_character_goes_straight_back_and_stays_while_it_loses_life(int life, bool straight)
    {
        var f = new Fixture();
        var from = f.Roles.Character.Position;
        var at = new Point(from.X + 20, from.Y);
        f.Roles.Character = f.Roles.Character with { Stats = new StatList([new Stat(StatId.Life, life * 256), new Stat(StatId.MaxLife, 300 * 256), new Stat(StatId.Mana, 200 * 256), new Stat(StatId.MaxMana, 200 * 256)]) };
        f.World.Monsters.Add(Foe(1, at, kind: MonsterId.Andariel, type: MonsterType.SuperUnique, life: 32_768));
        f.World.Monsters.Add(Foe(3, from, kind: MonsterId.Guard, life: 32_768));
        f.World.Monsters.AddRange(Enumerable.Range(0, 6).Select(i => Foe((uint)i + 10, new Point(at.X + 6, at.Y - 5 + 2 * i), kind: MonsterId.DoomKnight, life: 32_768)));
        f.Roles.Unhurt.UnionWith(f.World.Monsters.Where(m => m.Id.Value != 3).Select(m => m.Id));
        // The mercenary comes out beside the character, and the boss loses a tenth of its life at each look with them at it.
        f.Movement.Landed = to =>
        {
            f.Roles.Character = f.Roles.Character with { Position = to };
            f.World.Monsters[f.World.Monsters.FindIndex(m => m.Id.Value == 3)] = Foe(3, to, kind: MonsterId.Guard, life: 32_768);
        };
        var (left, looks) = (32_768, 0);
        f.Clock.OnWait = () =>
        {
            if (++looks > 200 || (f.World.Monsters.First(m => m.Id.Value == 3).Position.DistanceTo(at) <= 6 && (left -= 3_300) <= 0))
                f.World.Monsters.RemoveAll(m => m.Id.Value == 1);
            else
                f.World.Monsters[0] = f.World.Monsters[0] with { Stats = new StatList([new Stat(StatId.Life, left)]) };
        };
        var fight = new MercenaryBossFight(f.Reader, f.Monsters, f.Roles.Heart, f.Roles, RecordingBus.Over(f.Roles, new Lands(f.Roles)), CharacterProfileProvider.Default, f.Reporter, f.Clock)
            { Lead = new LeadOff(f.Monsters, f.Roles.Heart, f.Roles, f.Movement, f.Reporter, f.Clock, f.Lines) };
        Assert.True(await fight.FightAsync(m => m.Id.Value == 1, "the Grand Vizier of Chaos"));
        if (straight)
            Assert.InRange(Assert.Single(f.Movement.Blinks).Point.DistanceTo(at), 2, 5);
        else
            Assert.True(f.Movement.Blinks.Count == 0 || f.Movement.Blinks[0].Point.DistanceTo(at) > 5);
    }

    // (100 % to 49 % beside the boss among eleven, casting on, the hop off held back by the lead-off just before; and straight in among nine again, 97 % to 46 %: run4064 05:58:47 and
    // 06:00:54, 25 December 2026.)
    [Fact]
    public async Task Losing_their_life_beside_the_boss_the_character_is_off_at_once_and_not_straight_back_among_as_many()
    {
        var f = new Fixture();
        var from = f.Roles.Character.Position;
        var at = new Point(from.X + 20, from.Y);
        var landed = new List<(DateTimeOffset At, double Off)>();
        void Life(int life) => f.Roles.Character = f.Roles.Character with { Stats = new StatList([new Stat(StatId.Life, life * 256), new Stat(StatId.MaxLife, 300 * 256), new Stat(StatId.Mana, 200 * 256), new Stat(StatId.MaxMana, 200 * 256)]) };
        Life(230); // (not well enough to go straight back: its guards are led off first)
        f.World.Monsters.Add(Foe(1, at, kind: MonsterId.Andariel, type: MonsterType.SuperUnique, life: 32_768));
        f.World.Monsters.Add(Foe(3, from, kind: MonsterId.Guard, life: 32_768));
        f.World.Monsters.AddRange(Enumerable.Range(0, 6).Select(i => Foe((uint)i + 10, new Point(at.X + 6, at.Y - 5 + 2 * i), kind: MonsterId.DoomKnight, life: 32_768)));
        f.Roles.Unhurt.UnionWith(f.World.Monsters.Where(m => m.Id.Value != 3).Select(m => m.Id));
        f.Movement.Landed = to =>
        {
            f.Roles.Character = f.Roles.Character with { Position = to };
            f.World.Monsters[f.World.Monsters.FindIndex(m => m.Id.Value == 3)] = Foe(3, to, kind: MonsterId.Guard, life: 32_768);
            landed.Add((f.Clock.Time.GetUtcNow(), to.DistanceTo(at)));
        };
        var (left, life, looks) = (32_768, 300, 0);
        f.Clock.OnWait = () =>
        {
            // (Beside the boss they lose life, away from it they drink themselves well again.)
            Life(life = f.Roles.Character.Position.DistanceTo(at) <= 8 ? Math.Max(60, life - 40) : 300);
            if (++looks > 200)
                f.World.Monsters.RemoveAll(m => m.Id.Value == 1);
            else
                f.World.Monsters[0] = f.World.Monsters[0] with { Stats = new StatList([new Stat(StatId.Life, left -= 100)]) };
        };
        var fight = new MercenaryBossFight(f.Reader, f.Monsters, f.Roles.Heart, f.Roles, RecordingBus.Over(f.Roles, new Lands(f.Roles)), CharacterProfileProvider.Default, f.Reporter, f.Clock)
            { Lead = new LeadOff(f.Monsters, f.Roles.Heart, f.Roles, f.Movement, f.Reporter, f.Clock, f.Lines) };
        await fight.FightAsync(m => m.Id.Value == 1, "the Grand Vizier of Chaos");
        var beside = landed.FindIndex(l => l.Off <= 5);
        Assert.True(beside > 0, string.Join("; ", landed));
        Assert.True(landed[beside + 1].Off > 8 && landed[beside + 1].At - landed[beside].At < TimeSpan.FromSeconds(1), string.Join("; ", landed));
        // Not straight in beside it again: by the way of a lead-off alone, five seconds after the last at the earliest.
        Assert.All(landed.Skip(beside + 2).Where(l => l.Off <= 5), l => Assert.True(l.At - landed[beside + 1].At >= TimeSpan.FromMilliseconds(500), string.Join("; ", landed)));
    }

    [Fact]
    public void Straight_back_to_a_boss_only_among_clearly_fewer_than_cost_the_character_their_life()
    {
        UnitId vizier = Foe(1, new Point(0, 0)).Id, infector = Foe(2, new Point(0, 0)).Id;
        Assert.False(MercenaryBossFight.AsManyAs(null, vizier, 11));
        Assert.True(MercenaryBossFight.AsManyAs((vizier, 11), vizier, 9));
        Assert.False(MercenaryBossFight.AsManyAs((vizier, 11), vizier, 7));
        Assert.False(MercenaryBossFight.AsManyAs((vizier, 11), infector, 11));
    }

    // (Lord De Seis's Doom Knights, extra strong: 100 % to 48 % of their life within a second among seven; run4066 06:32:04, 25 December 2026.)
    [Theory]
    [InlineData(7, 5, true)]
    [InlineData(2, 5, false)]
    [InlineData(7, 6, false)]
    public void Nobody_lands_for_a_boss_among_guards_that_strike_harder(int guards, int mod, bool hard) =>
        Assert.Equal(hard, MercenaryBossFight.StrikesHard(Enumerable.Range(0, guards).Select(i => Foe((uint)i + 2, new Point(100 + i, 100), kind: MonsterId.DoomKnight) with { Mods = [mod] })));

    // (Run4040 23:41:57: a chaser beside the character passed for the crowd at the seal, and it was led off without coming along.)
    [Fact]
    public async Task One_chasing_the_character_does_not_pass_for_those_about_the_seal()
    {
        var f = new Fixture();
        var seal = f.Roles.Character.Position;
        f.Roles.Character = f.Roles.Character with { Position = new Point(seal.X + 30, seal.Y) };
        f.World.Monsters.AddRange(Enumerable.Range(0, 6).Select(i => Foe((uint)i + 1, new Point(seal.X - i % 3, seal.Y - 3 + i), kind: MonsterId.DoomKnight)));
        f.World.Monsters.Add(Foe(20, new Point(seal.X + 33, seal.Y), kind: MonsterId.StormCaster));
        f.Movement.Landed = to => f.Roles.Character = f.Roles.Character with { Position = to };
        f.Clock.OnWait = () =>
        {
            var me = f.Roles.Character.Position;
            f.World.Monsters[^1] = f.World.Monsters[^1] with { Position = new Point(me.X + 3, me.Y) };
        };
        Assert.False(await new LeadOff(f.Monsters, f.Roles.Heart, f.Roles, f.Movement, f.Reporter, f.Clock, f.Lines).OffAsync(seal, "Seal"));
        Assert.True(f.Movement.Blinks.Count <= 1, string.Join("; ", f.Movement.Blinks));
    }

    // (Run4055 03:29:41, 25 December 2026: thirteen Doom Knights beat on the character while three others, 40 off, were waited for.)
    [Fact]
    public async Task Among_others_that_close_in_the_character_does_not_stand_waiting_for_those_about_the_seal()
    {
        var f = new Fixture();
        var seal = f.Roles.Character.Position;
        f.Roles.Character = f.Roles.Character with { Position = new Point(seal.X + 45, seal.Y) };
        // Three about the seal, on their way at a step a look; five others that are at the character three looks later.
        f.World.Monsters.AddRange(Enumerable.Range(0, 3).Select(i => Foe((uint)i + 1, new Point(seal.X, seal.Y - 1 + i), kind: MonsterId.DoomKnight)));
        f.World.Monsters.AddRange(Enumerable.Range(0, 5).Select(i => Foe((uint)i + 10, new Point(seal.X + 65, seal.Y - 2 + i), kind: MonsterId.DoomKnight)));
        f.Movement.Landed = to => f.Roles.Character = f.Roles.Character with { Position = to };
        var among = 0;
        f.Clock.OnWait = () =>
        {
            var me = f.Roles.Character.Position;
            among = f.World.Monsters.Count(m => m.Id.Value >= 10 && m.Position.DistanceTo(me) <= 6) >= 3 ? among + 1 : 0;
            Assert.True(among < 3, "stood among them");
            for (var i = 0; i < f.World.Monsters.Count; i++)
                if (f.World.Monsters[i] is var m && m.Position.DistanceTo(me) > 2 && (m.Id.Value < 10 ? 1 : 4) is var pace)
                    f.World.Monsters[i] = m with { Position = new Point(m.Position.X + pace * Math.Sign(me.X - m.Position.X), m.Position.Y + Math.Sign(me.Y - m.Position.Y)) };
        };
        await new LeadOff(f.Monsters, f.Roles.Heart, f.Roles, f.Movement, f.Reporter, f.Clock, f.Lines).OffAsync(seal, "Seal", 1, CancellationToken.None);
        Assert.NotEmpty(f.Movement.Blinks);
    }

    // (Run4059 04:21:22, 25 December 2026: fifteen fought the mercenary at Lord De Seis, now one and now another a step nearer, and the character stood 6 s twice.)
    [Fact]
    public async Task Now_one_and_now_another_a_step_nearer_is_not_waited_for_as_the_pack_on_its_way()
    {
        var f = new Fixture();
        var seal = f.Roles.Character.Position;
        f.Roles.Character = f.Roles.Character with { Position = new Point(seal.X + 40, seal.Y) };
        f.World.Monsters.AddRange(Enumerable.Range(0, 15).Select(i => Foe((uint)i + 1, new Point(seal.X, seal.Y - 7 + i), kind: MonsterId.DoomKnight)));
        var (from, first, looks) = (f.Clock.Time.GetTimestamp(), TimeSpan.Zero, 0);
        f.Clock.OnWait = () =>
        {
            var i = looks++ / 16 % 15;
            if (looks % 16 == 1) // (one every 0.4 s)
                f.World.Monsters[i] = f.World.Monsters[i] with { Position = new Point(f.World.Monsters[i].Position.X + 2, f.World.Monsters[i].Position.Y) };
        };
        f.Movement.Landed = to =>
        {
            if (first == TimeSpan.Zero)
                first = f.Clock.Time.GetElapsedTime(from);
            f.Roles.Character = f.Roles.Character with { Position = to };
        };
        await new LeadOff(f.Monsters, f.Roles.Heart, f.Roles, f.Movement, f.Reporter, f.Clock, f.Lines).OffAsync(seal, "Seal");
        Assert.NotEmpty(f.Movement.Blinks);
        Assert.InRange(first, TimeSpan.Zero, TimeSpan.FromSeconds(1.5));
    }

    // (Run4069 07:17:36, 25 December 2026: eleven about Lord De Seis crept nearer too slowly ever to arrive, and the character stood 6 s for them.)
    [Fact]
    public async Task Those_that_creep_too_slowly_to_arrive_are_not_stood_for()
    {
        var f = new Fixture();
        var seal = f.Roles.Character.Position;
        f.Roles.Character = f.Roles.Character with { Position = new Point(seal.X + 40, seal.Y) };
        f.World.Monsters.AddRange(Enumerable.Range(0, 11).Select(i => Foe((uint)i + 1, new Point(seal.X, seal.Y - 5 + i), kind: MonsterId.DoomKnight)));
        var (from, first, looks) = (f.Clock.Time.GetTimestamp(), TimeSpan.Zero, 0);
        f.Clock.OnWait = () =>
        {
            if (++looks % 24 == 0) // (all of them, a step every 0.6 s)
                for (var i = 0; i < 11; i++)
                    f.World.Monsters[i] = f.World.Monsters[i] with { Position = new Point(f.World.Monsters[i].Position.X + 1, f.World.Monsters[i].Position.Y) };
        };
        f.Movement.Landed = to =>
        {
            if (first == TimeSpan.Zero)
                first = f.Clock.Time.GetElapsedTime(from);
            f.Roles.Character = f.Roles.Character with { Position = to };
        };
        await new LeadOff(f.Monsters, f.Roles.Heart, f.Roles, f.Movement, f.Reporter, f.Clock, f.Lines).OffAsync(seal, "Seal");
        Assert.NotEmpty(f.Movement.Blinks);
        Assert.InRange(first, TimeSpan.Zero, TimeSpan.FromSeconds(1.5));
    }

    // (Run4048 01:08:37, 25 December 2026: they fought the mercenary 15 off, on the move and never nearer, and the character stood 6 s for them.)
    [Fact]
    public async Task Those_near_that_fight_the_mercenary_are_led_off_without_standing_for_them()
    {
        var f = new Fixture();
        var seal = f.Roles.Character.Position;
        f.World.Monsters.AddRange(Enumerable.Range(0, 5).Select(i => Foe((uint)i + 1, new Point(seal.X - 15, seal.Y - 2 + i), kind: MonsterId.DoomKnight) with { Mode = 2 }));
        var (from, first) = (f.Clock.Time.GetTimestamp(), TimeSpan.Zero);
        f.Movement.Landed = to =>
        {
            if (first == TimeSpan.Zero)
                first = f.Clock.Time.GetElapsedTime(from);
            f.Roles.Character = f.Roles.Character with { Position = to };
        };
        await new LeadOff(f.Monsters, f.Roles.Heart, f.Roles, f.Movement, f.Reporter, f.Clock, f.Lines).OffAsync(seal, "Seal");
        Assert.NotEmpty(f.Movement.Blinks);
        Assert.InRange(first, TimeSpan.FromMilliseconds(1), TimeSpan.FromSeconds(1.5));
    }

    // From the landing before they have not seen the character: shown to them, clear of them all, then led off; from farther off two hops nearer
    // (one hop from 47 off the Infector of Souls left its twelve guards 25 off, run4053 02:41:18, 25 December 2026).
    [Theory]
    [InlineData(35)]
    [InlineData(48)]
    public async Task Those_that_have_not_seen_the_character_are_shown_them_first(int off)
    {
        var f = new Fixture();
        var seal = f.Roles.Character.Position;
        f.Roles.Character = f.Roles.Character with { Position = new Point(seal.X + off, seal.Y) };
        f.World.Monsters.AddRange(Enumerable.Range(0, 10).Select(i => Foe((uint)i + 1, new Point(seal.X - i % 3, seal.Y - 5 + i), kind: MonsterId.DoomKnight)));
        f.Movement.Landed = to =>
        {
            Assert.All(f.World.Monsters, m => Assert.True(m.Position.DistanceTo(to) >= 8));
            f.Roles.Character = f.Roles.Character with { Position = to };
        };
        var seen = false;
        f.Clock.OnWait = () =>
        {
            var me = f.Roles.Character.Position;
            seen |= f.World.Monsters.Any(m => m.Position.DistanceTo(me) <= 20);
            for (var i = 0; seen && i < f.World.Monsters.Count; i++)
                if (f.World.Monsters[i] is var m && m.Position.DistanceTo(me) > 2)
                    f.World.Monsters[i] = m with { Position = new Point(m.Position.X + Math.Sign(me.X - m.Position.X), m.Position.Y + Math.Sign(me.Y - m.Position.Y)) };
        };
        Assert.True(await new LeadOff(f.Monsters, f.Roles.Heart, f.Roles, f.Movement, f.Reporter, f.Clock, f.Lines).OffAsync(seal, "Seal"));
        Assert.True(f.Roles.Character.Position.DistanceTo(seal) <= 8, $"{f.Roles.Character.Position}");
        Assert.All(f.World.Monsters, m => Assert.True(m.Position.DistanceTo(seal) > 20, $"{m.Position}"));
    }

    private sealed class Lands(Roles roles) : IWalker
    {
        public List<Point> To { get; } = [];

        public Task WalkToAsync(MapGrid grid, Point target, int arriveWithin, bool fight, Func<bool>? until = null, string? what = null, CancellationToken cancellationToken = default)
        {
            To.Add(target);
            roles.Character = roles.Character with { Position = target };
            return Task.CompletedTask;
        }
    }

    [Fact]
    public void The_character_steps_off_a_boss_who_is_on_them_to_where_they_are_still_in_sight()
    {
        var aside = MercenaryBossFight.Aside(Open(), new Point(103, 100), new Point(100, 100));
        Assert.InRange(aside!.Value.DistanceTo(new Point(100, 100)), MercenaryBossFight.Close, MercenaryBossFight.Far);
        Assert.True(aside.Value.X > 103); // (the side the character is on)
    }

    private static PlainBossTactic ByMercenary(Fixture f) =>
        new(f.Reader, f.Monsters, f.Roles.Heart, f.Roles, RecordingBus.Over(f.Roles, new StepByStep(f.Roles)), f.Fight.Proof, f.Clock, null,
            new MercenaryBossFight(f.Reader, f.Monsters, f.Roles.Heart, f.Roles, RecordingBus.Over(f.Roles, new StepByStep(f.Roles)), CharacterProfileProvider.Default, f.Reporter, f.Clock));

    [Fact]
    public async Task A_boss_never_seen_is_not_taken_for_killed()
    {
        var f = new Fixture();
        var plain = new PlainBossTactic(f.Reader, f.Monsters, f.Roles.Heart, f.Roles, RecordingBus.Over(f.Roles), f.Fight.Proof, f.Clock);
        Assert.False(await plain.FightAsync(new BossContext(m => m.Class == MonsterId.Andariel, "Andariel", f.Roles.Character)));
        // Their body beside them is their death seen.
        f.World.Monsters.Add(Foe(1, new Point(110, 100), kind: MonsterId.Andariel, type: MonsterType.SuperUnique, life: 0));
        Assert.True(await plain.FightAsync(new BossContext(m => m.Class == MonsterId.Andariel, "Andariel", f.Roles.Character)));
    }

    [GoldenFact]
    public async Task A_boss_who_makes_their_guards_is_fought_before_them()
    {
        // Blood Raven lets out zombies as long as Blood Raven lives; Andariel's guards are no more than they are.
        Assert.Equal([1u], await FoughtAmongFourZombies(MonsterId.BloodRaven));
        Assert.Equal([1u], await FoughtAmongFourZombies(MonsterId.Nihlathak)); // (blows up the corpses of the guards)
        Assert.DoesNotContain(1u, (await FoughtAmongFourZombies(MonsterId.Andariel)).Take(1));

        static async Task<List<uint>> FoughtAmongFourZombies(MonsterId boss)
        {
            var f = new Fixture(GoldenGame.Install!.Data);
            var fights = new List<uint>();
            f.World.Monsters.Add(Foe(1, new Point(110, 100), kind: boss, type: MonsterType.SuperUnique, life: 32_768));
            for (var i = 0; i < 4; i++)
                f.World.Monsters.Add(Foe(2 + (uint)i, new Point(104, 98 + i)));
            f.Roles.OnFight = (id, _) =>
            {
                fights.Add(id.Value);
                var at = f.World.Monsters.FindIndex(m => m.Id == id);
                f.World.Monsters[at] = f.World.Monsters[at] with { Stats = new StatList([new Stat(StatId.Life, 0)]) };
            };
            var plain = new PlainBossTactic(f.Reader, f.Monsters, f.Roles.Heart, f.Roles, RecordingBus.Over(f.Roles), f.Fight.Proof, f.Clock);
            Assert.True(await plain.FightAsync(new BossContext(m => m.Class == boss, boss.ToString(), f.Roles.Character)));
            return fights;
        }
    }

    // (Hephasto's in the River of Flame: 37 of 44 down for 2 % of a life, and left for Hephasto as others walked in; run4388 23:02:00, 28 December 2026.)
    [GoldenTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Guards_who_breed_are_fought_on_while_they_fall_and_left_for_the_boss_when_they_do_not(bool fall)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.World.Monsters.Add(Foe(1, new Point(110, 100), kind: MonsterId.Hephasto, type: MonsterType.SuperUnique, life: 32_768));
        for (var i = 0; i < 4; i++)
            f.World.Monsters.Add(Foe(2 + (uint)i, new Point(104, 98 + i), kind: MonsterId.Grotesque, life: 32_768));
        var (coming, left, waysOut) = (12, -1, 0);
        f.Roles.OnFight = (id, _) =>
        {
            if (id.Value == 1 && left < 0)
                left = f.World.Monsters.Count(m => m.Id.Value != 1 && m.GetStat(StatId.Life) > 0);
            var at = f.World.Monsters.FindIndex(m => m.Id == id);
            f.World.Monsters[at] = f.World.Monsters[at] with { Stats = new StatList([new Stat(StatId.Life, fall || id.Value == 1 ? 0 : 30_000)]) };
            if (coming-- > 0)
                f.World.Monsters.Add(Foe(20 + (uint)coming, new Point(104, 98 + coming % 4), kind: MonsterId.Grotesque, life: 32_768));
        };
        var rounds = new BossRounds(f.Reader, f.Monsters, f.Roles.Heart, f.Roles, RecordingBus.Over(f.Roles), f.Fight.Proof, f.Clock, null, byMercenary: null);

        await rounds.FightAsync(new BossContext(m => m.Class == MonsterId.Hephasto, "Hephasto", f.Roles.Character), _ =>
        {
            waysOut++;
            return Task.CompletedTask;
        }, CancellationToken.None);

        // (Fewer than three are no guard to fight first.)
        Assert.Equal(fall, left < 3);
        Assert.True(left >= 0);
        // The way out stands where the character first sees the boss, and again where they are once the guards are done with.
        Assert.Equal(2, waysOut);
    }

    // (Run3869 19:28:27, 22 December 2026: the mercenary fell to Mephisto's guards, and the character fought Mephisto alone.)
    [GoldenFact]
    public async Task A_mercenary_lost_to_the_guards_is_brought_back_before_the_boss()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.World.Monsters.Add(Foe(1, new Point(110, 100), kind: MonsterId.Andariel, type: MonsterType.SuperUnique, life: 32_768));
        for (var i = 0; i < 4; i++)
            f.World.Monsters.Add(Foe(2 + (uint)i, new Point(104, 98 + i)));
        var fights = new List<uint>();
        f.Roles.OnFight = (id, _) =>
        {
            fights.Add(id.Value);
            var at = f.World.Monsters.FindIndex(m => m.Id == id);
            f.World.Monsters[at] = f.World.Monsters[at] with { Stats = new StatList([new Stat(StatId.Life, 0)]) };
        };
        var plain = new PlainBossTactic(f.Reader, f.Monsters, f.Roles.Heart, f.Roles, RecordingBus.Over(f.Roles), f.Fight.Proof, f.Clock)
            { BringBack = () => fights.Count > 0 ? "their mercenary is dead" : null };
        var need = await Assert.ThrowsAsync<D2Dotnet.Automation.World.NeedTownException>(() => plain.FightAsync(new BossContext(m => m.Class == MonsterId.Andariel, "Andariel", f.Roles.Character)));
        Assert.Equal("their mercenary is dead; Andariel is next", need.Message);
        Assert.NotEmpty(fights);
        Assert.DoesNotContain(1u, fights);
    }

    // The walk up to them ends once Andariel's guards are in reach. With Blood Raven's, who are left for them, it ended at each
    // step: twelve rounds gone in no time, and the quest without a shot at them.
    [GoldenFact]
    public async Task A_boss_who_makes_their_guards_is_walked_up_to_past_them()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.World.Monsters.Add(Foe(1, new Point(140, 100), kind: MonsterId.BloodRaven, type: MonsterType.SuperUnique, life: 32_768));
        for (var i = 0; i < 4; i++)
            f.World.Monsters.Add(Foe(2 + (uint)i, new Point(104, 98 + i)));
        var fights = new List<uint>();
        f.Roles.OnFight = (id, _) =>
        {
            fights.Add(id.Value);
            f.World.Monsters[0] = f.World.Monsters[0] with { Stats = new StatList([new Stat(StatId.Life, 0)]) };
        };
        var plain = new PlainBossTactic(f.Reader, f.Monsters, f.Roles.Heart, f.Roles, RecordingBus.Over(f.Roles, new StepByStep(f.Roles)), f.Fight.Proof, f.Clock);

        Assert.True(await plain.FightAsync(new BossContext(m => m.Class == MonsterId.BloodRaven, "Blood Raven", f.Roles.Character)));
        Assert.Equal([1u], fights);
    }

    // (Teleported onto the spot Lord De Seis stood on, 36 off, among nine Doom Knights: run4031 22:14:32, 24 December 2026.)
    [GoldenTheory]
    [InlineData(true, false)]
    [InlineData(false, false)] // the hop does not go: walked up to, as without one
    [InlineData(true, true)] // guards the character can hurt beside the boss: hopped all the same (run4034 22:46:20)
    public async Task A_boss_out_of_range_is_hopped_to_a_shot_at_not_walked_up_to(bool goes, bool guarded)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.World.Monsters.Add(Foe(1, new Point(136, 100), kind: MonsterId.OblivionKnight, type: MonsterType.SuperUnique, life: 32_768));
        if (guarded)
            f.World.Monsters.AddRange(Enumerable.Range(2, 4).Select(i => Foe((uint)i, new Point(138, 98 + i), kind: MonsterId.DoomKnight)));
        var spot = new Point(118, 100);
        var from = new List<int>();
        f.Roles.OnFight = (_, _) =>
        {
            from.Add((int)f.Roles.Character.Position.DistanceTo(new Point(136, 100)));
            f.World.Monsters[0] = f.World.Monsters[0] with { Stats = new StatList([new Stat(StatId.Life, 0)]) };
        };
        var (asked, fetched) = (0, 0);
        var hop = new Moving { Blink = goes };
        var plain = new PlainBossTactic(f.Reader, f.Monsters, f.Roles.Heart, f.Roles, RecordingBus.Over(f.Roles, new StepByStep(f.Roles)), f.Fight.Proof, f.Clock)
        {
            Movement = hop,
            ShotSpot = (_, _) =>
            {
                asked++;
                if (goes)
                    f.Roles.Character = f.Roles.Character with { Position = spot };
                return spot;
            },
            // (The potions gone to the mercenary among the boss's guards: more are fetched before the hop, not on the spot. Run4201 00:53:47, 27 December 2026.)
            Restock = _ =>
            {
                Assert.True(asked == 0 || !goes);
                return Task.FromResult(++fetched == 1);
            },
        };

        Assert.True(await plain.FightAsync(new BossContext(m => m.Class == MonsterId.OblivionKnight, "Lord De Seis", f.Roles.Character)));
        Assert.Equal(goes ? 2 : 3, fetched); // (asked at each look at the boss from afar: walked up to, one more)
        Assert.Equal(goes ? [spot] : [], hop.Blinks.Select(b => b.Point));
        Assert.Equal(1, asked);
        Assert.All(from, off => Assert.Equal(goes ? 18 : 20, off)); // (each fight, a guard's too, from the spot)
        Assert.NotEmpty(from);
    }

    // (The walk up to Lord De Seis hopped in among four Doom Knights, 100 % to 42 % in 2 s: run4052 02:23:52, 25 December 2026.)
    [GoldenFact]
    public async Task Guards_that_leave_no_spot_for_a_shot_are_led_off_the_boss()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var boss = new Point(130, 100);
        f.World.Monsters.Add(Foe(1, boss, kind: MonsterId.OblivionKnight, type: MonsterType.SuperUnique, life: 32_768));
        f.World.Monsters.AddRange(Enumerable.Range(2, 4).Select(i => Foe((uint)i, new Point(128, 98 + i), kind: MonsterId.DoomKnight, life: 32_768)));
        f.Roles.Unhurt.UnionWith(Enumerable.Range(2, 4).Select(i => new UnitId((uint)i)));
        f.Movement.Landed = to =>
        {
            Assert.All(f.World.Monsters, m => Assert.True(m.Position.DistanceTo(to) >= 8, $"{m.Position} by {to}"));
            f.Roles.Character = f.Roles.Character with { Position = to };
        };
        f.Clock.OnWait = () =>
        {
            var me = f.Roles.Character.Position;
            for (var i = 1; i < f.World.Monsters.Count; i++)
                if (f.World.Monsters[i] is var m && m.Position.DistanceTo(me) > 2)
                    f.World.Monsters[i] = m with { Position = new Point(m.Position.X + Math.Sign(me.X - m.Position.X), m.Position.Y + Math.Sign(me.Y - m.Position.Y)) };
        };
        var shots = 0;
        f.Roles.OnFight = (_, _) =>
        {
            shots++;
            Assert.All(f.World.Monsters.Skip(1), m => Assert.True(m.Position.DistanceTo(f.Roles.Character.Position) >= 8));
            f.World.Monsters[0] = f.World.Monsters[0] with { Stats = new StatList([new Stat(StatId.Life, 0)]) };
        };
        // A spot 18 from the boss, once the guards are well off it.
        Point? Spot() => new[] { new Point(130, 118), new Point(130, 82), new Point(148, 100), new Point(112, 100) }
            .Where(p => p.DistanceTo(f.Roles.Character.Position) <= 24 && f.World.Monsters.Skip(1).All(m => m.Position.DistanceTo(p) >= 18)).Select(p => (Point?)p).FirstOrDefault();
        var plain = new PlainBossTactic(f.Reader, f.Monsters, f.Roles.Heart, f.Roles, RecordingBus.Over(f.Roles, new StepByStep(f.Roles)), f.Fight.Proof, f.Clock)
        {
            Movement = f.Movement,
            ShotSpot = (_, _) => Spot(),
            Lead = new LeadOff(f.Monsters, f.Roles.Heart, f.Roles, f.Movement, f.Reporter, f.Clock, f.Lines),
        };

        Assert.True(await plain.FightAsync(new BossContext(m => m.Class == MonsterId.OblivionKnight, "Lord De Seis", f.Roles.Character)));
        Assert.Equal(1, shots);
        Assert.True(f.Movement.Blinks.Count >= 2);
    }

    // (Twelve rounds in a second behind Doom Knights no fire hurts, De Seis left at full life: run4033 22:35:57, 24 December 2026.)
    [GoldenFact]
    public async Task A_boss_with_no_shot_at_it_from_here_is_hopped_to_one()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.World.Monsters.Add(Foe(1, new Point(118, 100), kind: MonsterId.OblivionKnight, type: MonsterType.SuperUnique, life: 32_768));
        var spot = new Point(118, 116);
        var fights = 0;
        f.Roles.OnFight = (_, _) =>
        {
            fights++;
            if (f.Roles.Character.Position == spot)
                f.World.Monsters[0] = f.World.Monsters[0] with { Stats = new StatList([new Stat(StatId.Life, 0)]) };
        };
        var hop = new Moving();
        var plain = new PlainBossTactic(f.Reader, f.Monsters, f.Roles.Heart, f.Roles, RecordingBus.Over(f.Roles, new StepByStep(f.Roles)), f.Fight.Proof, f.Clock)
        {
            Movement = hop,
            ShotSpot = (_, _) =>
            {
                f.Roles.Character = f.Roles.Character with { Position = spot };
                return spot;
            },
        };

        Assert.True(await plain.FightAsync(new BossContext(m => m.Class == MonsterId.OblivionKnight, "Lord De Seis", f.Roles.Character)));
        Assert.Equal(spot, Assert.Single(hop.Blinks).Point);
        Assert.Equal(2, fights);
    }

    // (Lord De Seis left at 67 %, each round ended by a hop out of their pack: run4028 21:59:10, 24 December 2026.)
    [GoldenTheory]
    [InlineData(4, true, 25)] // 4 % off at a time: fought to the end
    [InlineData(0, false, 12)] // nothing off it: left after the twelve
    public async Task A_boss_is_fought_on_for_as_long_as_it_loses_life(int off, bool killed, int rounds)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.World.Monsters.Add(Foe(1, new Point(110, 100), kind: MonsterId.OblivionKnight, type: MonsterType.SuperUnique, life: 32_768));
        var (fights, life) = (0, 100);
        f.Roles.OnFight = (_, _) =>
        {
            fights++;
            f.Clock.Fake.Advance(TimeSpan.FromSeconds(2));
            life = Math.Max(0, life - off);
            f.World.Monsters[0] = f.World.Monsters[0] with { Stats = new StatList([new Stat(StatId.Life, 32_768 * life / 100)]) };
        };
        var plain = new PlainBossTactic(f.Reader, f.Monsters, f.Roles.Heart, f.Roles, RecordingBus.Over(f.Roles, new StepByStep(f.Roles)), f.Fight.Proof, f.Clock);

        Assert.Equal(killed, await plain.FightAsync(new BossContext(m => m.Class == MonsterId.OblivionKnight, "Lord De Seis", f.Roles.Character)));
        Assert.Equal(rounds, fights);
    }

    // (A Meteor behind a Blizzard, its cost given back at the same look: three missiles of it fell and it was clicked for again; run4275 20:24:48, 27 December 2026.)
    [Fact]
    public void A_cast_has_gone_when_a_missile_of_its_own_is_there()
    {
        var there = new List<Missile> { new() { Id = new UnitId(1), Name = "meteorcenter" } };
        var trait = new D2Dotnet.Data.SkillTrait(SkillId.Meteor, Element.Fire, ["meteorcenter"], false, true) { Cooldown = TimeSpan.FromSeconds(1.2) };
        var them = new MainPlayer { Class = CharacterClass.Sorceress, Stats = new StatList([new Stat(StatId.Mana, 252)]), States = [StateId.Cooldown] };
        var sign = new CastSign(them, 26.5, cools: true, CastSign.NewMissileOf(trait, () => there));
        Assert.False(sign.Went(them)); // (the one before still falls)
        there.Add(new Missile { Id = new UnitId(2), Name = "blizzardcenter" });
        Assert.False(sign.Went(them));
        there.Add(new Missile { Id = new UnitId(3), Name = "MeteorCenter" });
        Assert.True(sign.Went(them));
        Assert.Null(CastSign.NewMissileOf(trait with { Cooldown = TimeSpan.Zero }, () => there));
    }

    // (A Meteor cast as a mana potion worked: its cost hidden, the wait for the next begun; run4028 21:59:08, 24 December 2026.)
    [Fact]
    public void A_cast_has_gone_when_the_mana_falls_or_the_wait_for_the_next_begins()
    {
        static MainPlayer With(int mana, bool cooling) => new() { Class = CharacterClass.Sorceress, Stats = new StatList([new Stat(StatId.Mana, mana)]), States = cooling ? [StateId.Cooldown] : [] };
        var sign = new CastSign(With(180, false), 24, cools: true);
        Assert.False(sign.Went(With(180, false)));
        Assert.True(sign.Went(With(205, true)));
        // Another skill's wait, on since before the click, is no sign of this one.
        sign = new CastSign(With(180, true), 24, cools: true);
        Assert.False(sign.Went(With(205, true)));
        Assert.True(sign.Went(With(181, true)));
        // Nor is it for a skill without one.
        Assert.False(new CastSign(With(180, false), 9, cools: false).Went(With(180, true)));

        // A Static Field for 9, 7 of them given back by the mercenary's Meditation at the same look (run4228 06:50:54); a point lost is none.
        Assert.True(new CastSign(With(371, false), 9, cools: false).Went(With(369, false)));
        Assert.False(new CastSign(With(371, false), 9, cools: false).Went(With(370, false)));
    }

    // (Static Field's 9 mana hidden by the 20 they regained at the same look; run4233 08:24:16, 27 December 2026.)
    [Fact]
    public void A_cast_begun_and_ended_with_the_mana_risen_meanwhile_has_gone()
    {
        static MainPlayer With(int mana, uint mode) => new() { Class = CharacterClass.Sorceress, Mode = mode, Stats = new StatList([new Stat(StatId.Mana, mana)]), States = [] };
        var sign = new CastSign(With(478, 1), 9, cools: false);
        Assert.False(sign.Went(With(478, 10)));
        Assert.False(sign.Went(With(498, 10)));
        Assert.True(sign.Went(With(498, 1)));
        // The end of the cast before it is not its own.
        sign = new CastSign(With(478, 10), 9, cools: false);
        Assert.False(sign.Went(With(498, 10)));
        Assert.False(sign.Went(With(498, 1)));
        // Nor is one broken off by a blow, or one with a wait of its own that did not begin.
        sign = new CastSign(With(478, 1), 9, cools: false);
        Assert.False(sign.Went(With(498, 10)));
        Assert.False(sign.Went(With(498, 4)));
        Assert.False(sign.Went(With(498, 1)));
        sign = new CastSign(With(478, 1), 24, cools: true);
        Assert.False(sign.Went(With(498, 10)));
        Assert.False(sign.Went(With(498, 1)));
    }

    // A walk that is where it goes at once, unless what it is walked for is there already.
    private sealed class AtOnceThere(Roles roles) : IWalker
    {
        public Task WalkToAsync(MapGrid grid, Point target, int arriveWithin, bool fight, Func<bool>? until = null, string? what = null, CancellationToken cancellationToken = default)
        {
            if (until?.Invoke() != true)
                roles.Character = roles.Character with { Position = target };
            return Task.CompletedTask;
        }
    }

    // Their walked a subtile at a time along the row, until what the walk is told to stop at.
    private sealed class StepByStep(Roles roles) : IWalker
    {
        public Task WalkToAsync(MapGrid grid, Point target, int arriveWithin, bool fight, Func<bool>? until = null, string? what = null, CancellationToken cancellationToken = default)
        {
            while (until?.Invoke() != true && roles.Character.Position.DistanceTo(target) > arriveWithin)
                roles.Character = roles.Character with { Position = new Point(roles.Character.Position.X + 1, roles.Character.Position.Y) };
            return Task.CompletedTask;
        }
    }

    // ---- Helpers ----

    // (The boss's walk and portal are not reached by these tests: built without their constructors.)
    private static T Uninitialized<T>() where T : class => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));

    private static RangedPositioning Positioning(Fixture f) => new(f.Hazards, f.Roles.Heart, f.Roles);

    // The bot's attack over the fixture: the table, with the Sorceress's Meteor round it sharing its motion tracker.
    private static (SkillTableAttack Attack, Clicks Input) AttackOf(Fixture f, FakeAim? leadAim = null, FakeTargeter? targeter = null, SkillOnTarget? damage = null)
    {
        var input = new Clicks();
        // (Stage 69, step 6: the ILegacyAttack seam's fake became fakes of the aim and the hover, and the real key binder
        // and mana rules over no game.)
        var aim = leadAim ?? new FakeAim();
        var keys = AttackRoles.Keys();
        var caster = new AnyKey();
        var motion = new MonsterMotionTracker(f.Clock.Time);
        var meteors = new SorceressMeteorTactics(f.Monsters, f.Roles.Heart, f.Mana, aim, keys, caster, input, f.Clock, motion) { Damage = damage };
        return (new SkillTableAttack(f.Reader, f.Monsters, f.Roles.Heart, new Lazy<IFieldUpkeep>(() => f.Fight), aim, targeter ?? new FakeTargeter(), f.Mana, keys, caster, input, f.Clock,
            new FlinchWatch(f.Clock.Time), motion, meteors) { Traps = new SkillCast(caster, aim, targeter ?? new FakeTargeter(), keys, input, f.Clock), Lead = leadAim is null ? null : new ShotLead(() => GoldenGame.Install!.Data.SkillTraits, motion, f.Reader, null, f.Clock.Time, f.Lines) }, input);
    }

    private static DoorService Doors(Fixture f, FakeNavigation? navigation = null)
    {
        var world = new MoveWorld();
        return new DoorService(world.Heart, world, RecordingBus.Over((navigation ?? new FakeNavigation()).Objects), f.Reader, f.Clock);
    }

    // An open level of 200 by 200 subtiles with walls at the points given.
    private static MapGrid Walled(IEnumerable<Point> walls)
    {
        var cells = new ushort[200 * 200];
        foreach (var wall in walls)
            cells[wall.Y * 200 + wall.X] = 0xFFFF;
        return new MapGrid(new MapLevel { Id = AreaId.BloodMoor, Bounds = new Rect(0, 0, 40, 40), Collision = new CollisionMap(200, 200, cells) });
    }

    /// <summary>An attack that notes what it attacked, and answers as told.</summary>
    private sealed class KeptAttack : IAttackStrategy
    {
        public List<string> Attacks { get; } = [];

        public bool StopsAtFirst { get; init; }

        public bool MeleesAll { get; init; }

        public IReadOnlyList<SkillId> RequiredSkills => [];

        public SkillId? Choose(MainPlayer player, Monster? target = null) => MeleesAll ? null : SkillId.FireBolt;

        public bool StopsAtFirstHit(MainPlayer player) => StopsAtFirst;

        public StatId? ResistanceAgainst(MainPlayer player) => StatId.FireResist;

        public bool Hurts { get; init; } = true;

        public bool CanHurt(MainPlayer player, Monster target) => Hurts;

        public bool Melees(MainPlayer player, Monster target) => MeleesAll;

        public Task AttackAsync(MainPlayer player, Monster target, CancellationToken cancellationToken = default)
        {
            Attack(player, target);
            return Task.CompletedTask;
        }

        public void Attack(MainPlayer player, Monster target) => Attacks.Add($"attack {target.Id.Value}");

        public SkillId? Selected { get; init; }
    }

    /// <summary>A boss tactic that notes it fought.</summary>
    private sealed class BossStub(string name, int priority, bool usable, List<string> asked) : IBossTactic
    {
        public int Priority => priority;

        public bool CanUse(BossContext context) => usable;

        public Task<bool> FightAsync(BossContext context, CancellationToken cancellationToken = default) => Task.FromResult(Fight(context));

        public bool Fight(BossContext context)
        {
            asked.Add(name);
            return true;
        }
    }

    /// <summary>A key for every skill, each select taken.</summary>
    private sealed class AnyKey : ISkillCaster
    {
        /// <summary>Whether their attacks are on the left button.</summary>
        public bool Left { get; init; }

        /// <summary>What was last put on the right button.</summary>
        public SkillId? Held { get; private set; }

        public int? KeyFor(SkillId skill) => 0x70;

        public Task<RightSkillSelection> SelectRightAsync(MainPlayer player, SkillId skill, SkillSelectTiming timing, string why,
            CancellationToken cancellationToken = default)
        {
            Held = skill;
            return Task.FromResult(RightSkillSelection.Selected);
        }

        public Task<bool> SelectLeftAsync(SkillId skill, SkillSelectTiming timing, string why, CancellationToken cancellationToken = default) => Task.FromResult(Left);

        public Task<bool> PressOrCastAsync(MainPlayer player, SkillId skill, int key, Action aim, string why,
            CancellationToken cancellationToken = default) => Task.FromResult(false);
    }

    /// <summary>The clicks, counted.</summary>
    private sealed class Clicks : IGameInput, IButtonHold
    {
        /// <summary>How often the right button was held, and let go of.</summary>
        public (int Down, int Up) Held { get; private set; }

        public IDisposable HoldRight()
        {
            Held = (Held.Down + 1, Held.Up);
            return new LetGo(() => Held = (Held.Down, Held.Up + 1));
        }

        public void HoldLeft(TimeSpan length)
        {
        }

        public void LetGoOfHeld()
        {
        }

        public void FollowHeld() => OnHeld?.Invoke();

        /// <summary>What happens at each look while the right button is held.</summary>
        public Action? OnHeld { get; set; }

        private sealed class LetGo(Action release) : IDisposable
        {
            public void Dispose() => release();
        }

        public int RightClicks { get; private set; }

        /// <summary>What a cast does (nothing, when null).</summary>
        public Action? OnCast { get; set; }

        public void AimAt((int X, int Y) screen)
        {
        }

        public void LeftClick()
        {
        }

        public void RightClick() => RightClicks++;

        /// <summary>The attacks from the left button, standing still.</summary>
        public int ShiftLeftClicks { get; private set; }

        public void ShiftLeftClick() => ShiftLeftClicks++;

        public void RightClickStandingStill()
        {
            RightClicks++;
            OnCast?.Invoke();
        }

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
