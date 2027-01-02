using System.Collections.Frozen;
using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Automation.Tests.Session;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Maps;

namespace D2Dotnet.Automation.Tests.Combat;

// Those that raise the others, shot from where a hop takes them, and the Meteor at one that stands still.
public sealed partial class FightEngineTests
{
    private static RaiserReach Raisers(Fixture f, bool hops = true) => new(f.Monsters, f.Hazards, _ => hops, (_, _) => true);

    // An Unraveler 14 away, with its Burning Dead between.
    private static Monster UnravelerBehindItsPack(Fixture f)
    {
        var raiser = Foe(1, new Point(114, 100), kind: MonsterId.Unraveler);
        f.World.Monsters.AddRange([raiser, Foe(2, new Point(107, 100), kind: MonsterId.BurningDead), Foe(3, new Point(107, 102), kind: MonsterId.BurningDead),
            Foe(4, new Point(106, 98), kind: MonsterId.BurningDead)]);
        return raiser;
    }

    // (Back for a shot at Griswold in the second the character had hopped clear, cursed and at 41 % life: dead 3 s later, run4190 22:37:05, 26 December 2026.)
    [Theory]
    [InlineData(41, 0.5, 25, true, 0, true)]
    [InlineData(80, 0.5, 25, true, 0, false)] // healed
    [InlineData(41, 6, 25, true, 0, false)] // long enough
    [InlineData(41, 0.5, 25, false, 0, false)] // nothing heals the character: no use in staying
    [InlineData(41, 0.5, 12, true, 0, false)] // in reach from here: shot at
    [InlineData(41, 0.5, 25, true, 5, false)] // one has come up
    public async Task Hopped_clear_for_their_life_the_character_heals_before_going_back(int life, double ago, int away, bool heals, int beside, bool stays)
    {
        var f = new Fixture();
        f.Roles.Character = f.Roles.Character with
        {
            Stats = new StatList([new Stat(StatId.Life, life * 256), new Stat(StatId.MaxLife, 100 * 256)]),
            States = heals ? [StateId.HealthPotion] : [],
        };
        var target = Foe(1, new Point(100 + away, 100));
        f.World.Monsters.Add(target);
        if (beside > 0)
            f.World.Monsters.Add(Foe(2, new Point(100, 100 + beside)));
        var hopped = f.Clock.Time.GetUtcNow().UtcDateTime - TimeSpan.FromSeconds(ago);
        var tactic = new HealClear(f.Monsters, () => hopped, f.Reporter, f.Clock);
        Assert.Equal(stays ? TacticResult.Handled : TacticResult.Pass, await tactic.TryAsync(f.Context(target)));
    }

    // (Hopped back in within the second of stepping back, 75 times of 261 in forty runs; run4308 04:45:54, 28 December 2026.)
    [GoldenTheory]
    [InlineData(35, 2, 0.1, 100, true)]
    [InlineData(35, 1, 0.1, 100, false)] // it stands: nothing is on its way
    [InlineData(19, 2, 0.1, 100, false)] // in a shot from there
    [InlineData(35, 2, 1.5, 100, false)] // long enough
    [InlineData(35, 2, 0.1, 80, false)] // struck there
    public async Task Stepped_back_from_one_running_up_the_character_lets_it_come_into_a_shot(int away, uint mode, double ago, int life, bool stays)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        StatList Life(int percent) => new([new Stat(StatId.Life, percent * 256), new Stat(StatId.MaxLife, 100 * 256)]);
        f.Roles.Character = f.Roles.Character with { Stats = Life(100) };
        var foe = Foe(1, new Point(100 + away, 100), kind: MonsterId.DoomKnight) with { Mode = mode };
        f.World.Monsters.Add(foe);
        var tactic = new LetRunnersCome(f.Monsters, f.Reporter, f.Clock);
        tactic.SteppedBack(f.Roles.Character, new Point(100, 100), [Foe(1, new Point(140, 100), kind: MonsterId.DoomKnight) with { Mode = 2 }], 20);
        f.Clock.Fake.Advance(TimeSpan.FromSeconds(ago));
        f.Roles.Character = f.Roles.Character with { Stats = Life(life) };
        Assert.Equal(stays ? TacticResult.Handled : TacticResult.Pass, await tactic.TryAsync(f.Context(foe)));
    }

    [GoldenFact]
    public async Task One_that_raises_the_others_is_hopped_to_where_it_can_be_shot_clear_of_its_pack()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var raiser = UnravelerBehindItsPack(f);
        var tactic = new ToTheRaiser(f.Monsters, Raisers(f), new KeptAttack { StopsAtFirst = true }, f.Movement, f.Reporter, f.Lines);
        f.Movement.Blink = true;

        Assert.Equal(TacticResult.Handled, await tactic.TryAsync(f.Context(raiser)));

        var to = Assert.Single(f.Movement.Blinks).Point;
        Assert.True(to.DistanceTo(raiser.Position) is >= 9 and <= 18);
        Assert.All(f.World.Monsters.Skip(1), m => Assert.True(m.Position.DistanceTo(to) >= 7));
        Assert.Null(D2Dotnet.Automation.World.MonsterQueries.InTheWay(to, raiser, f.World.Monsters));
        // Not for one that raises nobody, nor with a Meteor to fall on it over their heads.
        Assert.Equal(TacticResult.Pass, await tactic.TryAsync(f.Context(f.World.Monsters[1])));
        Assert.Equal(TacticResult.Pass, await new ToTheRaiser(f.Monsters, Raisers(f), new KeptAttack(), f.Movement, f.Reporter).TryAsync(f.Context(raiser)));
    }

    [GoldenTheory]
    [InlineData(2, false, true)] // two that shoot: hopped to all the same
    [InlineData(5, false, false)] // a pack of them: not into their line
    [InlineData(5, true, true)] // which the character stands in already: no worse there
    public void No_landing_for_a_shot_lies_in_the_line_of_a_pack_that_shoots(int archers, bool seen, bool lands)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var raiser = Foe(1, new Point(seen ? 114 : 132, 100), kind: MonsterId.Unraveler);
        f.World.Monsters.Add(raiser);
        for (var i = 0; i < archers; i++)
            f.World.Monsters.Add(Foe((uint)(i + 2), new Point(raiser.Position.X + 2, 96 + 2 * i), kind: MonsterId.BoneArcher));
        var reach = new RaiserReach(f.Monsters, f.Hazards, _ => true, (_, _) => true) { Shoots = (m, _) => m.Class == MonsterId.BoneArcher };
        Assert.Equal(lands, reach.Landing(f.Roles.Character, raiser, f.Roles.GridHere()) is not null);
    }

    // (20 to 26 ms for each of a pack of Hell Witches, half of it for a hop the character does not have: run4720 21:23:58, 2 January 2027.)
    [GoldenTheory]
    [InlineData(false, true, 0)] // on foot, a wall between: nothing to work out
    [InlineData(false, false, 1)] // on foot, in sight: how far they reach, once
    [InlineData(true, true, 2)] // with a hop: how far the shot flies as well
    public void What_the_character_would_cast_is_asked_only_where_it_matters(bool hops, bool wall, int asked)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var at = f.Roles.Character.Position;
        var cells = new ushort[200 * 200];
        for (var y = 0; wall && y < 200; y++)
            cells[y * 200 + at.X + 4] = CollisionMap.BlockPlayer | CollisionMap.MissileBarrier;
        var grid = new MapGrid(new MapLevel { Id = AreaId.ThroneOfDestruction, Bounds = new Rect(0, 0, 40, 40), Collision = new CollisionMap(200, 200, cells) });
        var witch = Foe(1, new Point(at.X + 9, at.Y), kind: MonsterId.HellWitch);
        f.World.Monsters.Add(witch);
        var times = 0;
        var shots = new CastReach(CharacterProfileProvider.Default, () => GoldenGame.Install!.Data.SkillTraits, () =>
        {
            times++;
            return new KeptAttack();
        });

        _ = new RaiserReach(f.Monsters, f.Hazards, _ => hops, (_, _) => false) { Reach = shots }.Reaches(f.Roles.Character, witch, grid);

        Assert.True(hops ? times >= asked : times == asked, $"asked {times} times");
    }

    // (Three Preserved Dead killed nine times over, two Horadrim Ancients raising them from behind them: run4347 13:26:54-13:28:25, 28 December 2026.)
    [GoldenTheory]
    [InlineData(MonsterId.HoradrimAncient, 2, 75, 75, false, MonsterId.PreservedDead, 6, true)]
    [InlineData(MonsterId.Unraveler, 2, 75, 75, false, MonsterId.BurningDead, 6, true)] // whoever raises them
    [InlineData(MonsterId.HoradrimAncient, 1, 75, 75, false, MonsterId.PreservedDead, 6, false)] // none of them raised yet
    [InlineData(MonsterId.HoradrimAncient, 2, 50, 50, false, MonsterId.PreservedDead, 6, false)] // not well
    [InlineData(MonsterId.HoradrimAncient, 2, 75, 95, false, MonsterId.PreservedDead, 6, false)] // losing much
    [InlineData(MonsterId.HoradrimAncient, 2, 75, 75, true, MonsterId.PreservedDead, 6, false)] // a hop is there: that one
    [InlineData(MonsterId.HoradrimAncient, 2, 75, 75, false, MonsterId.UndeadSoulKiller, 6, false)] // one that blows up
    [InlineData(MonsterId.HoradrimAncient, 2, 75, 75, false, MonsterId.PreservedDead, 0, false)] // one on the way
    [InlineData(MonsterId.PreservedDead, 2, 75, 75, false, MonsterId.PreservedDead, 6, false)] // it raises nobody
    public void On_foot_one_that_raises_what_was_killed_is_walked_to(MonsterId kind, int kills, int life, int before, bool hops, MonsterId other, int beside, bool walks)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.Roles.Character = f.Roles.Character with { Stats = new StatList([new Stat(StatId.Life, life), new Stat(StatId.MaxLife, 100)]) };
        var at = f.Roles.Character.Position;
        var raiser = Foe(1, new Point(at.X + 18, at.Y), kind);
        f.World.Monsters.AddRange([raiser, Foe(2, new Point(at.X + 3, at.Y + beside), other)]);
        var sightings = new D2Dotnet.Automation.World.MonsterSightings();
        var monsters = new D2Dotnet.Automation.World.MonsterQueries(f.Reader, f.Data, f.Roles, new Lazy<D2Dotnet.Automation.World.IHurtCheck>(() => f.Roles)) { Sightings = sightings };
        for (var i = 0; i < kills; i++)
            sightings.Killed(new UnitId(7), f.Now);
        var vitals = new D2Dotnet.Automation.Survival.VitalsHistory();
        vitals.Add(f.Now.AddSeconds(-1), before);
        var reach = new RaiserReach(monsters, f.Hazards, _ => hops, (_, _) => true) { Time = f.Clock.Time, Vitals = vitals };

        Assert.Equal(walks, reach.WalksTo(f.Roles.Character, raiser, f.Roles.GridHere()));
        // A new game's monsters are others.
        sightings.ForgetGame();
        Assert.False(reach.WalksTo(f.Roles.Character, raiser, f.Roles.GridHere()));
    }

    // (Eleven steps back in 3 s in a Holy Freeze, from a pack that comes 14 a second: run4348 13:36:55-13:37:03, 28 December 2026.)
    [GoldenTheory]
    [InlineData(MonsterId.FleshHunter, 100, 20, true)]
    [InlineData(MonsterId.FleshHunter, 40, 7, false)] // chilled
    [InlineData(MonsterId.FleshHunter, -10, 7, false)] // and in a Holy Freeze
    [InlineData(MonsterId.FleshHunter, -10, 20, false)] // one who casts from afar just the same
    [InlineData(MonsterId.Zombie, 40, 20, true)] // slower than the character even so
    public async Task Slowed_to_half_their_run_nobody_steps_back_on_foot_from_what_comes_faster(MonsterId kind, int speed, int reach, bool steps)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.Movement.Blink = false;
        f.Roles.Character = f.Roles.Character with { Stats = new StatList([new Stat(StatId.Life, 80), new Stat(StatId.MaxLife, 100), new Stat(StatId.VelocityPercent, speed)]) };
        var kite = new Kite(f.Monsters, f.Hazards, new FlinchWatch(f.Clock.Time), f.Movement, f.Roles, f.Reporter, f.Clock);
        var at = f.Roles.Character.Position;
        var target = Foe(1, new Point(at.X + 2, at.Y), kind);
        f.World.Monsters.AddRange([target, Foe(2, new Point(at.X + 2, at.Y + 2), kind)]);

        await kite.TryAsync(f.Context(target, reach: reach));

        Assert.Equal(steps, f.Movement.Moves.Count > 0);
    }

    [GoldenFact]
    public async Task One_that_curses_them_is_hopped_to_as_one_that_raises_the_others_is()
    {
        // (The Chaos Sanctuary, run3594 23:47:16: "Hopped to ... for a shot at OblivionKnight 88, which curses them (it was out of
        // reach, 24 away): 16 from it now". Before, only a summoner was hopped to, and the fights left for a curser out of reach
        // ended at once.)
        var f = new Fixture(GoldenGame.Install!.Data);
        var curser = Foe(1, new Point(114, 100), kind: MonsterId.OblivionKnight);
        f.World.Monsters.AddRange([curser, Foe(2, new Point(107, 100), kind: MonsterId.DoomKnight), Foe(3, new Point(107, 102), kind: MonsterId.DoomKnight)]);
        var tactic = new ToTheRaiser(f.Monsters, Raisers(f), new KeptAttack { StopsAtFirst = true }, f.Movement, f.Reporter, f.Lines);
        f.Movement.Blink = true;

        Assert.Equal(TacticResult.Handled, await tactic.TryAsync(f.Context(curser)));
        var to = Assert.Single(f.Movement.Blinks).Point;
        Assert.Null(D2Dotnet.Automation.World.MonsterQueries.InTheWay(to, curser, f.World.Monsters));
        Assert.Contains(f.Lines.Lines, l => l.Contains("which curses them", StringComparison.Ordinal));
        // Not for one that neither curses nor raises.
        Assert.Equal(TacticResult.Pass, await tactic.TryAsync(f.Context(f.World.Monsters[1])));
    }

    // (Lord De Seis on their platform behind eighteen steps of lava, no spot within range of them but the lava and their guards: the character was put down beside them, 81 % to 3 % of
    // their life in 2 s; run4066 06:19:46, 25 December 2026.)
    [GoldenFact]
    public async Task A_boss_across_the_lava_is_shot_at_from_the_near_edge()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var cells = new ushort[200 * 200];
        for (var y = 113; y <= 130; y++)
            for (var x = 30; x < 200; x++)
                cells[y * 200 + x] = 0x0001;
        var grid = new MapGrid(new MapLevel { Id = AreaId.ChaosSanctuary, Bounds = new Rect(0, 0, 40, 40), Collision = new CollisionMap(200, 200, cells) });
        grid.Overlay(new Rect(0, 0, 200, 200), cells); // (as the running game has it: a generated map's lava is taken for a wall)
        f.Roles.Character = f.Roles.Character with { Position = new Point(100, 92) };
        var boss = Foe(1, new Point(100, 134), kind: MonsterId.OblivionKnight, type: MonsterType.SuperUnique);
        f.World.Monsters.AddRange([boss, .. Enumerable.Range(0, 8).Select(i => Foe((uint)i + 2, new Point(93 + 2 * i, 137), kind: MonsterId.DoomKnight))]);
        var shots = new CastReach(CharacterProfileProvider.Default, () => GoldenGame.Install!.Data.SkillTraits, () => new KeptAttack());
        RaiserReach Reach(CastReach? cast) => new(f.Monsters, f.Hazards, _ => true, (_, _) => true) { Reach = cast };

        var to = Reach(shots).Landing(f.Roles.Character, boss, grid);
        Assert.True(to is { Y: <= 112 } spot && spot.DistanceTo(boss.Position) <= 24, $"{to}");
        // (Without knowing how far the shot flies: nowhere.)
        Assert.Null(Reach(null).Landing(f.Roles.Character, boss, grid));

        // There, the character shoots over it, and does not set out for the way round.
        f.Roles.Character = f.Roles.Character with { Position = to!.Value };
        var approach = new Approach(f.Monsters, f.Roles.Heart, f.Fight, f.Movement, f.Reporter, 18) { Shots = shots };
        var session = f.Context(boss);
        Assert.Equal(TacticResult.Pass, await approach.TryAsync(new FightContext(session.Session, f.Roles.Character, boss, () => grid) { Reach = 18 }));
        Assert.NotEqual(TacticResult.Pass, await new Approach(f.Monsters, f.Roles.Heart, f.Fight, f.Movement, f.Reporter, 18)
            .TryAsync(new FightContext(session.Session, f.Roles.Character, boss, () => grid) { Reach = 18 }));
    }

    // (Decrepify on them, and the hop for a shot at Lord De Seis landed 12 from five Doom Knights: dead a second later; run4043 00:28:07, 25 December 2026.)
    [GoldenFact]
    public void While_a_curse_multiplies_what_they_take_the_hop_for_a_shot_stays_clear_for_a_cast_more()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var raiser = UnravelerBehindItsPack(f);
        var player = f.Roles.Character;
        var cursed = player with { States = [StateId.Decrepify] };
        double Off(Point to, MainPlayer who) => f.World.Monsters.Skip(1).Min(m => m.Position.DistanceTo(to) - f.Monsters.Comes(m, RaiserReach.CastsClear(who) * who.CastingFrames / 25.0));

        Assert.Equal((2, 3), (RaiserReach.CastsClear(player), RaiserReach.CastsClear(cursed)));
        Assert.True(Raisers(f).Landing(player, raiser, f.Roles.GridHere()) is { } to && Off(to, player) >= 7);
        Assert.True(Raisers(f).Landing(cursed, raiser, f.Roles.GridHere()) is not { } far || Off(far, cursed) >= 7);
    }

    // (14 from Nihlathak for a shot, moved away from them to 21, back to 13 and away again: 4.6 s without an attack; run4169 13:14:39, 26 December 2026.)
    [GoldenTheory]
    [InlineData(MonsterId.Nihlathak)]
    [InlineData(MonsterId.OblivionKnight)]
    public void A_hop_for_a_shot_at_a_boss_lands_outside_what_the_character_moves_away_from_it_for(MonsterId kind)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var boss = Foe(1, new Point(122, 100), kind: kind, type: MonsterType.SuperUnique);
        f.World.Monsters.Add(boss);
        var player = f.Roles.Character with { Stats = new StatList([.. f.Roles.Character.Stats, new Stat(StatId.FasterCastRate, 40)]) };
        var fled = BossKite.FledWithin(f.Monsters.Comes(boss, 2 * player.CastingFrames / 25.0), RangedPositioning.CastRange) + RaiserReach.LandsOff;
        Assert.True(fled > 14, $"{fled}: no room to be moved away from");
        Assert.True(Raisers(f).Landing(player, boss, f.Roles.GridHere()) is { } to && to.DistanceTo(boss.Position) > fled, $"moved away from within {fled}");
    }

    [GoldenFact]
    public async Task An_aura_enchanted_boss_is_hopped_to_as_one_that_curses_them_is()
    {
        // (The Chaos Sanctuary's door, run3596 00:05:39: in a boss's Conviction aura their fire was 12 and their cold -26.)
        var f = new Fixture(GoldenGame.Install!.Data);
        var boss = Foe(1, new Point(114, 100), kind: MonsterId.DoomKnight, mods: [(int)MonsterMod.ExtraStrong, (int)MonsterMod.AuraEnchanted]);
        f.World.Monsters.AddRange([boss, Foe(2, new Point(107, 100), kind: MonsterId.DoomKnight), Foe(3, new Point(107, 102), kind: MonsterId.DoomKnight)]);
        var tactic = new ToTheRaiser(f.Monsters, Raisers(f), new KeptAttack { StopsAtFirst = true }, f.Movement, f.Reporter, f.Lines);
        f.Movement.Blink = true;

        Assert.Equal(1, f.Monsters.KillFirstRank(boss));
        Assert.Equal(TacticResult.Handled, await tactic.TryAsync(f.Context(boss)));
        Assert.Contains(f.Lines.Lines, l => l.Contains("whose aura is on them", StringComparison.Ordinal));
    }

    // (Out of the cover taken in the same second, back into the lines of four: run4308 04:46:16, 28 December 2026.)
    [GoldenTheory]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    public async Task No_hop_to_one_first_to_kill_leaves_a_cover_or_the_ground_held(bool inCover, bool held, bool hops)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var boss = Foe(1, new Point(132, 100), kind: MonsterId.DoomKnight, mods: [(int)MonsterMod.AuraEnchanted]);
        f.World.Monsters.Add(boss);
        f.Movement.Blink = true;
        var ground = new HeldGround();
        using var hold = held ? ground.Hold(new Point(100, 100), 3, "the moat's far side") : null;
        var tactic = new ToTheRaiser(f.Monsters, Raisers(f), new KeptAttack { StopsAtFirst = true }, f.Movement, f.Reporter, f.Lines) { InCover = _ => inCover, Ground = ground };
        Assert.Equal(hops ? TacticResult.Handled : TacticResult.Pass, await tactic.TryAsync(f.Context(boss)));
    }

    // (Talic, an Ancient with an aura, was hopped to three times in 18 s while they ran at the character; run4272 18:58:34-18:58:41, 27 December 2026.)
    [GoldenTheory]
    [InlineData(4, false)] // on its way to them
    [InlineData(0, true)] // standing off
    public async Task One_with_an_aura_that_comes_by_itself_is_not_hopped_to(int step, bool hops)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var motion = new MonsterMotionTracker(f.Clock.Time);
        var boss = Foe(1, new Point(132 + 2 * step, 100), kind: MonsterId.DoomKnight, mods: [(int)MonsterMod.AuraEnchanted]);
        for (var i = 0; i < 2; i++)
        {
            motion.Read([boss]);
            f.Clock.Fake.Advance(TimeSpan.FromMilliseconds(500));
            boss = boss with { Position = new Point(boss.Position.X - step, 100) };
        }

        motion.Read([boss]);
        f.World.Monsters.Add(boss);
        f.Movement.Blink = true;
        var tactic = new ToTheRaiser(f.Monsters, Raisers(f), new KeptAttack { StopsAtFirst = true }, f.Movement, f.Reporter, f.Lines) { Motion = motion };
        Assert.Equal(hops ? TacticResult.Handled : TacticResult.Pass, await tactic.TryAsync(f.Context(boss)));
    }

    // (Three Super Healing Potions and a full rejuvenation left in the bag as the character fled the Ancients with an empty belt; run4272 18:59:00, 27 December 2026.)
    [GoldenTheory]
    [InlineData(4, 40, true)] // a column left, and every monster far off
    [InlineData(4, 14, false)] // one is upon them before it is over
    [InlineData(5, 40, false)] // enough in the belt
    public async Task The_belt_is_filled_from_the_bag_in_a_quiet_moment_before_it_is_empty(int healing, int away, bool fills)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var foe = Foe(1, new Point(100 + away, 100), kind: MonsterId.DoomKnight);
        f.World.Monsters.Add(foe);
        Item Potion(int n, ItemLocation where) => new()
        {
            Id = new UnitId(2000 + (uint)n), Class = ItemId.SuperHealingPotion, Location = where, Position = new Point(n, 0),
            Info = new ItemInfo(ItemId.SuperHealingPotion, ItemKind.Misc, "", "", "", "", "", "", ItemTypeCode.HealingPotion, 1, 1, 0, 0),
        };
        f.World.Inventory = new Inventory
        {
            Items = [Potion(50, ItemLocation.Inventory)], Belt = new Belt { Equipped = ItemId.PlatedBelt, Items = [.. Enumerable.Range(0, healing).Select(n => Potion(n, ItemLocation.Belt))] },
        };
        var filled = 0;
        var bus = RecordingBus.Of((object command) => command is D2Dotnet.Automation.Survival.RefillBelt ? (object?)++filled : null);
        var tactic = new BeltRunsDry(f.Reader, bus, f.Clock) { Monsters = f.Monsters };
        Assert.Equal(fills ? TacticResult.Handled : TacticResult.Pass, await tactic.TryAsync(f.Context(foe)));
        Assert.Equal(fills ? 1 : 0, filled);
    }

    // (Twelve Super Healing Potions left in Osmund's bag, an Ancient 10 steps off for twenty seconds; run4610 15:42:58, 1 January 2027.)
    [GoldenTheory]
    [InlineData(false, 10, true)] // on foot, no better moment comes
    [InlineData(false, 4, false)] // within its reach
    [InlineData(true, 10, false)] // the hop away comes first
    [InlineData(true, 30, true)]
    public async Task An_empty_belt_is_filled_on_foot_with_a_boss_near_but_not_in_reach(bool hops, int away, bool fills)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.Movement.Blink = hops;
        var boss = Foe(1, new Point(100 + away, 100), kind: MonsterId.AncientBarbarian2, type: MonsterType.SuperUnique);
        f.World.Monsters.Add(boss);
        f.World.Inventory = new Inventory
        {
            Items =
            [
                new Item
                {
                    Id = new UnitId(2050), Class = ItemId.SuperHealingPotion, Location = ItemLocation.Inventory, Position = new Point(0, 0),
                    Info = new ItemInfo(ItemId.SuperHealingPotion, ItemKind.Misc, "", "", "", "", "", "", ItemTypeCode.HealingPotion, 1, 1, 0, 0),
                },
            ],
            Belt = new Belt { Equipped = ItemId.PlatedBelt },
        };
        var filled = 0;
        var bus = RecordingBus.Of((object command) => command is D2Dotnet.Automation.Survival.RefillBelt ? (object?)++filled : null);
        var profiles = new CharacterProfileProvider([Profiles.BoneNecro with { Class = f.Roles.Heart.Player().Class }]);
        await new BeltRunsDry(f.Reader, bus, f.Clock) { Monsters = f.Monsters, Profiles = profiles, Movement = f.Movement }.TryAsync(f.Context(boss));
        Assert.Equal(fills ? 1 : 0, filled);
    }

    // (Osmund with the bag open as some thirty ran up, and dead three seconds later; run4569 04:31:35, 31 December 2026.)
    [GoldenTheory]
    [InlineData(1, 3, true)]
    [InlineData(5, 3, false)] // so many upon them, and healing potions left
    [InlineData(5, 0, true)] // none left: the character needs them to live
    public async Task The_belt_is_not_filled_with_a_throng_upon_them_unless_no_healing_potion_is_left(int about, int healing, bool fills)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.World.Monsters.AddRange(Enumerable.Range(0, about).Select(i => Foe((uint)(i + 1), new Point(105, 98 + i), kind: MonsterId.DoomKnight)));
        Item Potion(int n, ItemLocation where, ItemId kind, string type) => new()
        {
            Id = new UnitId(2000 + (uint)n), Class = kind, Location = where, Position = new Point(n, 0),
            Info = new ItemInfo(kind, ItemKind.Misc, "", "", "", "", "", "", type, 1, 1, 0, 0),
        };
        f.World.Inventory = new Inventory
        {
            Items = [Potion(50, ItemLocation.Inventory, ItemId.SuperHealingPotion, ItemTypeCode.HealingPotion), Potion(51, ItemLocation.Inventory, ItemId.RejuvenationPotion, ItemTypeCode.RejuvPotion)],
            Belt = new Belt { Equipped = ItemId.PlatedBelt, Items = [.. Enumerable.Range(0, healing).Select(n => Potion(n, ItemLocation.Belt, ItemId.SuperHealingPotion, ItemTypeCode.HealingPotion))] },
        };
        var filled = 0;
        var bus = RecordingBus.Of((object command) => command is D2Dotnet.Automation.Survival.RefillBelt ? (object?)++filled : null);
        await new BeltRunsDry(f.Reader, bus, f.Clock) { Monsters = f.Monsters }.TryAsync(f.Context(f.World.Monsters[0]));
        Assert.Equal(fills ? 1 : 0, filled);
    }

    // (Among 26 in Baal's throne room for a shot at an Oblivion Knight, then 25 hops in the middle of them: run4290 01:07:57, 28 December 2026.)
    [GoldenTheory]
    [InlineData(5, true)]
    [InlineData(12, false)]
    public void No_hop_into_a_throng_for_a_shot_at_one_and_out_of_one_to_where_few_of_it_are(int about, bool hops)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var knight = Foe(1, new Point(130, 100), kind: MonsterId.OblivionKnight);
        // (Beside and behind it, none in the line.)
        var pack = Enumerable.Range(0, about).Select(i => Foe((uint)(i + 2), new Point(132 + i % 3, 94 + i), kind: MonsterId.DoomKnight)).ToList();
        f.World.Monsters.Add(knight);
        f.World.Monsters.AddRange(pack);
        Assert.Equal(hops, Raisers(f).Landing(f.Roles.Character, knight, f.Context(knight).Grid) is not null);

        var all = f.World.Monsters.Select(m => m.Position).ToList();
        var there = new Point(118, 100);
        var landing = OutOfThePack.Landing(f.Context(knight).Grid, there, all, reach: 20)!.Value;
        Assert.True(OutOfThePack.Throng(all, landing) <= Math.Max(4, about / 3));
    }

    // (Past four Hell Witches from two Blood Lords: run4292 01:20:46, 28 December 2026.)
    [Fact]
    public void A_hop_back_from_those_running_up_goes_away_from_the_shooters_behind_them_not_past_them()
    {
        Point me = new(100, 100);
        List<Point> enemies = [new(108, 99), new(108, 101), new(116, 92), new(116, 97), new(116, 103), new(116, 108)];
        var to = OutOfThePack.Landing(new Fixture().Context(Foe(1, enemies[0])).Grid, me, enemies, reach: 20)!.Value;
        Assert.True(to.X < me.X, $"{to}");
    }

    [GoldenFact]
    public async Task Another_fight_is_left_for_a_raiser_only_when_the_character_can_shoot_it_from_somewhere()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        UnravelerBehindItsPack(f);
        var other = f.Context(f.World.Monsters[1]);
        Assert.Equal(TacticResult.End("left for a summoner"), await new SummonerPriority(f.Monsters, f.Blacklist) { Reach = Raisers(f) }.TryAsync(other));
        Assert.Equal(TacticResult.Pass, await new SummonerPriority(f.Monsters, f.Blacklist) { Reach = Raisers(f, hops: false) }.TryAsync(other));
        // (A fight aside from one out of reach, for a raiser in reach only: run4487 03:10:46, 30 December 2026.)
        FightContext Aside(int reach) => new(new FightSession(other.Target.Id, other.Target, "", other.Session.Started, other.Session.Deadline) { Aside = true }, other.Player, other.Target, f.Roles.GridHere) { Reach = reach };
        Assert.Equal(TacticResult.Pass, await new SummonerPriority(f.Monsters, f.Blacklist) { Reach = Raisers(f) }.TryAsync(Aside(2)));
        Assert.Equal(TacticResult.End("left for a summoner"), await new SummonerPriority(f.Monsters, f.Blacklist) { Reach = Raisers(f) }.TryAsync(Aside(40)));
    }

    // (Durance of Hate, 14 December 2026, 17:10:47: the character went for a Dark Lord 25 off while two dolls ran at them.)
    [GoldenFact]
    public async Task One_that_blows_up_as_it_dies_is_shot_on_its_way_before_anything_else_and_hopped_from_at_once_again()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        Monster lord = Foe(1, new Point(104, 112), kind: MonsterId.DarkLord), doll = Foe(2, new Point(116, 100), kind: MonsterId.UndeadStygianDoll),
            far = Foe(3, new Point(130, 100), kind: MonsterId.UndeadStygianDoll);
        f.World.Monsters.AddRange([lord, doll, far]);
        var (selector, priority) = (new SummonersFirstSelector(f.Monsters), new SummonerPriority(f.Monsters, f.Blacklist));
        Assert.Equal(doll, selector.Next(f.Roles.Character, f.Context(lord).Grid, [lord, doll, far]));
        Assert.Equal(lord, selector.Next(f.Roles.Character, f.Context(lord).Grid, [lord, far]));
        Assert.Equal(TacticVerdict.End, (await priority.TryAsync(f.Context(lord))).Verdict);
        // Once for each: passed by for what the character is there for, the fight goes on.
        Assert.Equal(TacticResult.Pass, await priority.TryAsync(f.Context(lord)));
        Assert.Equal(TacticResult.Pass, await priority.TryAsync(f.Context(doll)));

        // The next one at them a second after a hop: another.
        f.World.Monsters.Clear();
        f.World.Monsters.Add(doll with { Position = new Point(105, 100) });
        f.Movement.Kind = MobilityKind.Blink;
        var hop = new OutOfThePack(f.Monsters, f.Movement, f.Reporter, f.Clock, f.Lines);
        Assert.Equal(TacticVerdict.End, (await hop.TryAsync(f.Context(doll))).Verdict);
        f.Clock.Fake.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(TacticVerdict.End, (await hop.TryAsync(f.Context(doll))).Verdict);
    }

    // (The Great Marsh, 14 December 2026: 18 of 36 Meteors aimed at a spot were never cast, half a second each.)
    [GoldenFact]
    public void A_blast_is_aimed_only_where_no_wall_lies_on_the_way_for_the_spells_the_game_refuses_there()
    {
        var f = new Fixture(GoldenGame.Install!.Data, Walled(Enumerable.Range(90, 21).Select(y => new Point(105, y))));
        var line = new SpotLine(() => f.Data.SkillTraits, f.Roles);
        Point character = new(100, 100), behind = new(112, 100), beside = new(100, 112);
        Assert.All(new[] { SkillId.Meteor, SkillId.Blizzard, SkillId.FireWall }, s => Assert.Equal((false, true), (line.Open(s, character, behind), line.Open(s, character, beside))));
        Assert.True(line.Open(SkillId.FireBall, character, behind));
    }

    // The eggs lie nearer than the maggot that laid them, and nearer still than its young.
    [GoldenFact]
    public async Task A_sand_maggot_is_fought_before_its_eggs_and_the_eggs_before_the_young()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        Monster layer = Foe(1, new Point(116, 100), kind: MonsterId.WorldKiller), egg = Foe(2, new Point(104, 100), kind: MonsterId.WorldKillerEgg),
            young = Foe(3, new Point(100, 103), kind: MonsterId.WorldKillerYoung);
        f.World.Monsters.AddRange([young, egg, layer]);
        var (selector, priority) = (new SummonersFirstSelector(f.Monsters) { Reach = Raisers(f) }, new SummonerPriority(f.Monsters, f.Blacklist) { Reach = Raisers(f) });
        var grid = f.Context(layer).Grid;

        Assert.Equal(layer, selector.Next(f.Roles.Character, grid, [young, egg, layer]));
        Assert.Equal(egg, selector.Next(f.Roles.Character, grid, [young, egg]));
        Assert.Equal(TacticResult.End("left for a summoner"), await priority.TryAsync(f.Context(egg)));
        Assert.Equal(TacticResult.End("left for a summoner"), await priority.TryAsync(f.Context(young)));
        Assert.Equal(TacticResult.Pass, await priority.TryAsync(f.Context(layer)));
        // Out of their reach, it ends no fight with an egg: the egg, as before.
        priority = new SummonerPriority(f.Monsters, f.Blacklist) { Reach = Raisers(f, hops: false) };
        Assert.Equal(TacticResult.Pass, await priority.TryAsync(f.Context(egg)));
        Assert.Equal(egg, new SummonersFirstSelector(f.Monsters) { Reach = Raisers(f, hops: false) }.Next(f.Roles.Character, grid, [young, egg, layer]));
    }

    [Fact]
    public void How_long_one_stands_still_is_counted_from_its_last_step_and_forgotten_with_the_game()
    {
        var clock = new FakeClock();
        var motion = new MonsterMotionTracker(clock.Time);
        var foe = Foe(1, new Point(110, 100));
        Assert.Equal(TimeSpan.Zero, motion.StillFor(foe));
        for (var i = 0; i <= 4; i++)
        {
            motion.Read([foe]);
            if (i < 4)
                clock.Fake.Advance(TimeSpan.FromSeconds(1));
        }

        Assert.Equal(TimeSpan.FromSeconds(4), motion.StillFor(foe));
        motion.Read([foe with { Position = new Point(111, 100) }]);
        Assert.Equal(TimeSpan.Zero, motion.StillFor(foe with { Position = new Point(111, 100) }));
        motion.ForgetGame();
        Assert.Equal(TimeSpan.Zero, motion.StillFor(foe with { Position = new Point(111, 100) }));
    }

    // (The Chaos Sanctuary's Oblivion Knights behind Doom Knights, immune to fire; run4028, 24 December 2026.)
    [GoldenTheory]
    [InlineData(MonsterId.OblivionKnight, MonsterId.Zombie, SkillId.Meteor)] // (it curses: over whoever stands before it)
    [InlineData(MonsterId.Zombie, MonsterId.DoomKnight, SkillId.Meteor)] // (a ball bursts on one it does not burn)
    [InlineData(MonsterId.Zombie, MonsterId.Zombie, SkillId.FireBall)] // (the one in front is as good)
    public void One_standing_behind_another_gets_a_Meteor_over_its_head_where_a_ball_is_lost_on_that_one(MonsterId target, MonsterId front, SkillId cast)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.Roles.Character = Fiery(f, mana: 1000);
        var (attack, _) = AttackOf(f);
        var foe = Foe(1, new Point(114, 100)) with { Class = target };
        f.World.Monsters.AddRange([foe, Foe(2, new Point(106, 100)) with { Class = front, Stats = new StatList([new Stat(StatId.Life, 100), new Stat(StatId.MaxLife, 100), new Stat(StatId.FireResist, front == MonsterId.DoomKnight ? 100 : 0)]) }]);
        attack.Motion.Read([foe]);
        f.Clock.Fake.Advance(TimeSpan.FromSeconds(0.6));
        attack.Motion.Read([foe]);
        Assert.Equal(cast, attack.Choose(f.Roles.Character, foe));
    }

    // (Four Fire Balls took 8 % off a Heirophant of Hell that stood for 8 s: run4217 04:15:13, 27 December 2026.)
    [GoldenTheory]
    [InlineData(100, SkillId.Meteor)]
    [InlineData(1, SkillId.FireBall)]
    public void One_alone_that_stood_for_two_seconds_and_outlives_a_Meteor_gets_one(int life, SkillId cast)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.Roles.Character = Fiery(f, mana: 1000);
        var (attack, _) = AttackOf(f, damage: new SkillOnTarget(GoldenGame.Install.Data, f.Monsters, () => Difficulty.Hell));
        var foe = Foe(1, new Point(112, 100), type: MonsterType.Champion, life: life) with { Stats = new StatList([new Stat(StatId.Life, Monster.FullLife * life / 100), new Stat(StatId.Level, 85)]) };
        attack.Motion.Read([foe]);
        f.Clock.Fake.Advance(TimeSpan.FromSeconds(2.1));
        attack.Motion.Read([foe]);
        Assert.Equal(cast, attack.Choose(f.Roles.Character, foe));
    }

    [Theory]
    [InlineData(20, true, true)]
    [InlineData(8, true, false)] // one beside the character: no time for a portal
    [InlineData(20, false, false)] // something left to drink
    public async Task With_nothing_left_to_drink_potions_are_fetched_in_a_fight_once_no_monster_is_near(int off, bool none, bool fetched)
    {
        var f = new Fixture();
        var foe = Foe(1, new Point(100 + off, 100));
        f.World.Monsters.Add(foe);
        var trips = 0;
        var tactic = new PotionsWhileClear(f.Monsters, () => none, _ => Task.FromResult(++trips > 0));
        var session = f.Context(foe);
        Assert.Equal(fetched ? TacticResult.Handled : TacticResult.Pass, await tactic.TryAsync(new FightContext(session.Session, f.Roles.Character, foe, f.Roles.GridHere)));
        Assert.Equal(fetched ? 1 : 0, trips);
    }

    [Theory]
    [InlineData(88, true, false, true)]
    [InlineData(60, true, false, false)] // no time for a portal's cast
    [InlineData(60, true, true, true)] // round a corner from all of them
    [InlineData(88, false, false, false)] // their portal near still
    public async Task A_portal_is_opened_in_the_fight_that_led_away_from_the_last_while_the_character_is_well_or_unseen(int life, bool opens, bool unseen, bool handled)
    {
        var f = new Fixture();
        var foe = Foe(1, new Point(108, 100));
        var asked = 0;
        var tactic = new WayOutKeptNear(_ => Task.FromResult(++asked > 0 && opens)) { Unseen = () => unseen };
        var session = f.Context(foe);
        var character = FakeGame.Alive(D2Dotnet.AreaId.FrozenRiver, life);
        Assert.Equal(handled ? TacticResult.Handled : TacticResult.Pass, await tactic.TryAsync(new FightContext(session.Session, character, foe, f.Roles.GridHere)));
        Assert.Equal(life >= 70 || unseen ? 1 : 0, asked);
    }

    // (Opened while the pack ran up and no trap stood, each of three ended in a flight 2 to 4 s later: run4486 03:05:42, 30 December 2026.)
    [Theory]
    [InlineData(true, 0, false)]
    [InlineData(true, 1, true)] // where none can be laid, the portal comes after the first attack
    [InlineData(false, 0, true)]
    public async Task A_trapper_lays_the_first_trap_of_a_fight_before_the_portal(bool noTrapYet, int attacks, bool opened)
    {
        var f = new Fixture();
        var foe = Foe(1, new Point(108, 100));
        var tactic = new WayOutKeptNear(_ => Task.FromResult(true)) { NoTrapYet = (_, _) => noTrapYet };
        var session = f.Context(foe).Session;
        session.Attacks = attacks;
        var character = FakeGame.Alive(D2Dotnet.AreaId.FrozenRiver, 88);
        Assert.Equal(opened ? TacticResult.Handled : TacticResult.Pass, await tactic.TryAsync(new FightContext(session, character, foe, f.Roles.GridHere)));
    }

    [GoldenFact]
    public void One_that_stood_still_for_more_than_two_seconds_among_two_others_gets_a_Meteor_before_a_ball_or_bolt()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.Roles.Character = Fiery(f, mana: 1000);
        var (attack, _) = AttackOf(f);
        var foe = Foe(1, new Point(112, 100), type: MonsterType.Champion);
        SkillId? After(double seconds, Monster at)
        {
            f.Clock.Fake.Advance(TimeSpan.FromSeconds(seconds));
            attack.Motion.Read([at]);
            return attack.Choose(f.Roles.Character, at);
        }

        Assert.Equal(SkillId.FireBall, After(0, foe));
        Assert.Equal(SkillId.FireBall, After(1, foe));
        Assert.Equal(SkillId.FireBall, After(1, foe)); // two seconds, not over
        Assert.Equal(SkillId.FireBall, After(0.1, foe)); // alone: not worth a Meteor
        f.World.Monsters.AddRange([foe, Foe(2, new Point(114, 101))]);
        Assert.Equal(SkillId.FireBall, After(0.1, foe)); // one other by it
        f.World.Monsters.Add(Foe(3, new Point(130, 100)));
        Assert.Equal(SkillId.FireBall, After(0.1, foe)); // the second out of the blast
        f.World.Monsters[2] = Foe(3, new Point(114, 98));
        Assert.Equal(SkillId.Meteor, After(0.1, foe));
        Assert.False(attack.StopsAtFirstHit(f.Roles.Character, foe));
        Assert.Equal(SkillId.FireBall, After(0.1, foe with { Position = new Point(113, 100) })); // it moved
        Assert.Equal(SkillId.Meteor, After(2.1, foe with { Position = new Point(113, 100) }));
        // Not the mana for one: the others, as before.
        f.Roles.Character = Fiery(f, mana: 20);
        Assert.NotEqual(SkillId.Meteor, After(0.1, foe with { Position = new Point(113, 100) }));
    }

    [GoldenFact]
    public async Task A_Meteor_is_not_chosen_again_before_the_game_casts_another()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.Roles.Character = Fiery(f, mana: 1000);
        var (attack, input) = AttackOf(f);
        var foe = Foe(1, new Point(112, 100), type: MonsterType.Champion);
        f.World.Monsters.AddRange([foe, Foe(2, new Point(114, 101)), Foe(3, new Point(114, 98))]);
        attack.Motion.Read([foe]);
        f.Clock.Fake.Advance(TimeSpan.FromSeconds(2.5));
        attack.Motion.Read([foe]);
        // Clicked for, but their mana never fell: the game did not take it, no Meteor is on its way and none cools.
        await attack.AttackAsync(f.Roles.Character, foe);
        Assert.Equal(SkillId.Meteor, attack.Selected);
        Assert.False(attack.Casts.Cooling(SkillId.Meteor));
        Assert.False(attack.Casts.SeenTo(foe.Position));
        attack.Motion.Read([foe]);
        Assert.Equal(SkillId.Meteor, attack.Choose(f.Roles.Character, foe));
        input.OnCast = () => f.Roles.Character = Fiery(f, (f.Roles.Character.GetStat(StatId.Mana) ?? 0) - 50);
        await attack.AttackAsync(f.Roles.Character, foe);
        Assert.Equal(SkillId.Meteor, attack.Selected);
        Assert.Equal(SkillId.FireBall, attack.Choose(f.Roles.Character, foe));
        f.Clock.Fake.Advance(TimeSpan.FromSeconds(1.3));
        attack.Motion.Read([foe]);
        Assert.Equal(SkillId.Meteor, attack.Choose(f.Roles.Character, foe));
    }

    // (The burst's 0.9 s passes in the cast before it; the next begins at its end, and its mana goes in its middle.)
    [GoldenFact]
    public async Task A_cast_begun_at_the_end_of_a_burst_is_seen_to_its_end()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.Roles.Character = Fiery(f, mana: 1000);
        var (attack, input) = AttackOf(f);
        var foe = Foe(1, new Point(112, 100), type: MonsterType.Champion);
        f.World.Monsters.AddRange([foe, Foe(2, new Point(114, 101)), Foe(3, new Point(114, 98))]);
        attack.Motion.Read([foe]);
        f.Clock.Fake.Advance(TimeSpan.FromSeconds(2.5));
        attack.Motion.Read([foe]);
        var start = f.Clock.Fake.GetUtcNow();
        input.OnCast = () =>
        {
            var at = (f.Clock.Fake.GetUtcNow() - start).TotalMilliseconds;
            f.Roles.Character = Fiery(f, at >= 1100 ? 950 : 1000) with { Mode = at is >= 500 and < 600 ? 1u : 10u };
        };

        await attack.AttackAsync(f.Roles.Character, foe);

        Assert.True(attack.Casts.Cooling(SkillId.Meteor));
        Assert.False(attack.Casts.WasRefusedFrom(SkillId.Meteor, f.Roles.Character.Position, foe.Position));
    }

    // (A second of casts at one beside them while seven came round, 100 % to 50 % and dead; Hephasto ran up over 1.5 s of casts, 79 % to 10 %: run4242 10:02:22
    // and 10:01:22, 27 December 2026.)
    [GoldenTheory]
    [InlineData(0, false, false)]
    [InlineData(1, false, false)] // two about are no pack
    [InlineData(2, false, true)] // a pack has gathered
    [InlineData(0, true, true)] // a unique whose blow lands before the next cast is over
    public async Task A_run_of_casts_ends_for_a_pack_that_gathers_or_a_hard_blow_about_to_land(int come, bool unique, bool ends)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.Roles.Character = Fiery(f, mana: 1000);
        var (attack, input) = AttackOf(f);
        var foe = Foe(1, new Point(102, 100));
        f.World.Monsters.Add(foe);
        if (unique)
            f.World.Monsters.Add(Foe(9, new Point(105, 100), kind: MonsterId.Hephasto, type: MonsterType.SuperUnique));
        var start = f.Clock.Fake.GetUtcNow();
        input.OnHeld = () =>
        {
            f.Roles.Character = Fiery(f, mana: 950) with { Mode = 10 };
            if (f.World.Monsters.Count == 1)
                f.World.Monsters.AddRange(Enumerable.Range(0, come).Select(i => Foe((uint)i + 2, new Point(100, 105 + i))));
        };

        await attack.AttackAsync(f.Roles.Character, foe);

        var took = (f.Clock.Fake.GetUtcNow() - start).TotalMilliseconds;
        Assert.True(ends == took < 500, $"{took} ms");
    }

    // (Blizzard clicked at a Bone Archer for 7 s, not one click taken; run4233 08:09:48-08:09:54, 27 December 2026.)
    [GoldenFact]
    public async Task A_skill_the_game_takes_no_click_of_is_left_for_another_after_a_few()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.Roles.Character = Fiery(f, mana: 1000) with { Mode = 1 };
        var (attack, input) = AttackOf(f);
        var foe = Foe(1, new Point(112, 100), type: MonsterType.Champion);
        f.World.Monsters.AddRange([foe, Foe(2, new Point(114, 101)), Foe(3, new Point(114, 98))]);
        attack.Motion.Read([foe]);
        f.Clock.Fake.Advance(TimeSpan.FromSeconds(2.5));
        attack.Motion.Read([foe]);
        var clicks = 0;
        input.OnCast = () => clicks++;

        await attack.AttackAsync(f.Roles.Character, foe);

        Assert.Equal(SkillCooldowns.UntakenClicks, clicks);
        Assert.False(attack.Casts.Cooling(SkillId.Meteor));
        Assert.True(attack.Casts.WasRefusedFrom(SkillId.Meteor, f.Roles.Character.Position, foe.Position));
        Assert.Equal(SkillId.FireBall, attack.Choose(f.Roles.Character, foe));
    }

    // (Three whole Meteors the game refused, 1.5 s with Hephasto running up: run4244 10:13:39, 27 December 2026.)
    [GoldenTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_blast_the_game_refuses_is_given_up_with_the_first_cast_that_came_to_nothing(bool goes)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.Roles.Character = Fiery(f, mana: 1000) with { Mode = 1 };
        var cooldowns = new SkillCooldowns(f.Clock.Time, () => f.Data.SkillTraits);
        var (blast, input, _) = BlastOf(f, cooldowns);
        var clicks = 0;
        // (Standing, five looks of a cast, standing again, and so on; the mana falls in the middle of one that goes.)
        input.OnCast = () => f.Roles.Character = Fiery(f, goes && clicks >= 3 ? 950 : 1000) with { Mode = clicks++ % 6 == 0 ? 1u : 10u };
        var at = new Point(112, 100);

        Assert.Equal(goes, await blast.CastAsync(f.Roles.Character, SkillId.Meteor, at, "at one"));

        Assert.Equal(goes ? 4 : 7, clicks);
        Assert.Equal(goes, cooldowns.Cooling(SkillId.Meteor));
        Assert.Equal(!goes, cooldowns.WasRefusedFrom(SkillId.Meteor, f.Roles.Character.Position, at));
    }

    private static (CrowdBlast Blast, Clicks Input, MonsterMotionTracker Motion) BlastOf(Fixture f, SkillCooldowns? cooldowns = null)
    {
        var (input, motion) = (new Clicks(), new MonsterMotionTracker(f.Clock.Time));
        // (Their mana falls with the cast.)
        input.OnCast = () => f.Roles.Character = Fiery(f, (f.Roles.Character.GetStat(StatId.Mana) ?? 0) - 50);
        return (new CrowdBlast(f.Reader, f.Monsters, motion, f.Roles.Heart, f.Mana, new AnyKey(), AttackRoles.Keys(), new FakeAim(), input, f.Clock,
            cooldowns ?? new SkillCooldowns(f.Clock.Time, () => f.Data.SkillTraits), logger: f.Lines), input, motion);
    }

    [GoldenFact]
    public async Task More_than_three_closing_in_on_their_bring_a_Meteor_down_at_their_own_feet()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.Roles.Character = Fiery(f, mana: 1000);
        var (blast, input, motion) = BlastOf(f);
        async Task<bool> Step(int off, int count, MonsterType type = MonsterType.Normal, MonsterId kind = MonsterId.Zombie)
        {
            f.World.Monsters.Clear();
            for (var i = 0; i < count; i++)
                f.World.Monsters.Add(Foe((uint)(i + 1), new Point(100 + off, 100 + i), type: type, kind: kind));
            motion.Read(f.World.Monsters);
            return await blast.BeforeAttackAsync(f.Roles.Character);
        }

        async Task<bool> Come(int count, MonsterType type = MonsterType.Normal)
        {
            motion.ForgetGame();
            Assert.False(await Step(12, count, type)); // too far off still
            f.Clock.Fake.Advance(TimeSpan.FromMilliseconds(500));
            return await Step(6, count, type);
        }

        Assert.False(await Come(3)); // three are not more than three
        Assert.True(await Come(4));
        Assert.Equal(1, input.RightClicks);
        Assert.Contains(f.Lines.Lines, l => l == "Meteor at their own feet: 4 Zombie closing in on them.");
        Assert.False(await Step(5, 4)); // the game does not cast another yet
        f.Clock.Fake.Advance(TimeSpan.FromSeconds(1.3));
        Assert.False(await Step(5, 4)); // near, but none comes closer any more: they shoot
        f.Clock.Fake.Advance(TimeSpan.FromSeconds(1.3));
        Assert.True(await Step(0, 4)); // at them already
        f.Clock.Fake.Advance(TimeSpan.FromSeconds(1.3));
        Assert.False(await Come(4, MonsterType.Unique)); // a boss about: the character steps away instead
        motion.ForgetGame();
        Assert.False(await Step(0, 4, kind: MonsterId.UndeadStygianDoll)); // those blow up at their feet as they die
        // Nor with one such near, whoever the others are: the cast would hold them there.
        f.Clock.Fake.Advance(TimeSpan.FromSeconds(1.3));
        f.World.Monsters.Clear();
        f.World.Monsters.AddRange([.. Enumerable.Range(1, 4).Select(i => Foe((uint)i, new Point(100, 98 + i))), Foe(9, new Point(95, 100), kind: MonsterId.UndeadStygianDoll)]);
        motion.Read(f.World.Monsters);
        Assert.False(await blast.BeforeAttackAsync(f.Roles.Character));
        f.World.Monsters.RemoveAt(4);
        Assert.True(await blast.BeforeAttackAsync(f.Roles.Character));
    }

    // (Run 2707, 14 December 2026: 279 as the round began, 299 at the click, 270 after it, the Meteor on its way and "not cast" told.)
    [GoldenFact]
    public async Task The_mana_the_character_regained_since_the_character_was_last_read_does_not_hide_a_cast()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var before = Fiery(f, mana: 279);
        f.Roles.Character = Fiery(f, mana: 320);
        var (blast, input, _) = BlastOf(f);
        Assert.True(await blast.CastAsync(before, SkillId.Meteor, new Point(112, 100), "at them"));
        Assert.Equal(1, input.RightClicks);
        Assert.Equal("Meteor at them.", f.Lines.Lines[^1]);
    }

    [GoldenFact]
    public async Task More_than_three_round_a_mercenary_who_stood_for_two_seconds_bring_a_Meteor_down_on_them()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.Roles.Character = Fiery(f, mana: 1000);
        var (blast, input, motion) = BlastOf(f);
        f.World.Monsters.Add(Foe(50, new Point(112, 100), kind: MonsterId.Guard));
        for (var i = 0; i < 4; i++)
            f.World.Monsters.Add(Foe((uint)(i + 1), new Point(113, 99 + i)));
        motion.Read(f.World.Monsters);
        Assert.False(await blast.BeforeAttackAsync(f.Roles.Character));
        f.Clock.Fake.Advance(TimeSpan.FromSeconds(2.1));
        motion.Read(f.World.Monsters);
        Assert.True(await blast.BeforeAttackAsync(f.Roles.Character));
        Assert.Equal(1, input.RightClicks);
        Assert.Contains(f.Lines.Lines, l => l.StartsWith("Meteor on their mercenary's spot: 4 Zombie round them", StringComparison.Ordinal));
        // They moved on, or only three are left: none.
        f.Clock.Fake.Advance(TimeSpan.FromSeconds(1.3));
        f.World.Monsters.RemoveAt(4);
        motion.Read(f.World.Monsters);
        Assert.False(await blast.BeforeAttackAsync(f.Roles.Character));
    }

    private static MainPlayer Fiery(Fixture f, int mana) => f.Roles.Character with
    {
        Stats = new StatList([new Stat(StatId.Life, 100), new Stat(StatId.MaxLife, 100), new Stat(StatId.Level, 8), new Stat(StatId.Mana, mana)]),
        Skills = new Dictionary<SkillId, SkillPoints> { [SkillId.FireBolt] = new(10, 0, 0), [SkillId.FireBall] = new(20, 0, 0), [SkillId.Meteor] = new(20, 0, 0) }.ToFrozenDictionary(),
    };
}
