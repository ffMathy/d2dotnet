using System.Collections.Frozen;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Automation.Tests.Session;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Maps;

namespace D2Dotnet.Automation.Tests.Combat;

// The Chaos Sanctuary's seals, runs 2777 to 2782: some 30 tries, no seal boss killed, 20 game leaves at 30-50 % cursed by
// Oblivion Knights. The guides (Maxroll's "Chaos Sanctuary Farming Guide" and "Meteor Sorceress", GamerGuides' "Chaos Sanctuary"):
// the Oblivion Knights first, keep from the packs, a Meteor on or ahead of what comes. And the user's rule: a blast after each
// teleport while monsters come at them.
public sealed partial class FightEngineTests
{
    [GoldenFact]
    public void Who_curses_is_in_the_games_tables()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        Assert.True(f.Monsters.LaysCurses(Foe(1, new Point(110, 100), MonsterId.OblivionKnight)));
        Assert.True(f.Monsters.LaysCurses(Foe(1, new Point(110, 100), MonsterId.Dominus)));
        Assert.False(f.Monsters.LaysCurses(Foe(1, new Point(110, 100), MonsterId.DoomKnight)));
        Assert.False(f.Monsters.LaysCurses(Foe(1, new Point(110, 100), MonsterId.VenomLord)));
        Assert.False(f.Monsters.LaysCurses(Foe(1, new Point(110, 100), MonsterId.Zombie)));
        // A maker before one that curses, one that curses before the rest.
        Assert.True(f.Monsters.KillFirstRank(Foe(1, new Point(110, 100), MonsterId.FallenShaman)) > f.Monsters.KillFirstRank(Foe(1, new Point(110, 100), MonsterId.OblivionKnight)));
        Assert.Equal(0, f.Monsters.KillFirstRank(Foe(1, new Point(110, 100), MonsterId.DoomKnight)));
    }

    [GoldenFact]
    public async Task The_Oblivion_Knight_goes_before_the_Doom_Knights_nearer_to_them()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var (doom, other, knight) = (Foe(1, new Point(105, 100), MonsterId.DoomKnight), Foe(2, new Point(104, 103), MonsterId.DoomKnight), Foe(3, new Point(100, 116), MonsterId.OblivionKnight));
        Assert.Equal(knight, new SummonersFirstSelector(f.Monsters).Next(f.Roles.Character, Open(), [doom, other, knight]));
        // Come into reach while the character fights a Doom Knight: that fight ends for them.
        f.World.Monsters.AddRange([doom, other, knight]);
        Assert.Equal(TacticResult.End("left for one that curses them, heals the others or whose aura is on them"), await new SummonerPriority(f.Monsters, f.Blacklist).TryAsync(f.Context(doom)));
        // Not again and again for one the next pick passes by (31 fights in 11 s at Lord De Seis: run4036 22:57:12); once it was fought, it is.
        var priority = new SummonerPriority(f.Monsters, f.Blacklist) { Time = f.Clock.Time };
        Assert.Equal(TacticVerdict.End, (await priority.TryAsync(f.Context(doom))).Verdict);
        Assert.Equal(TacticResult.Pass, await priority.TryAsync(f.Context(doom)));
        Assert.Equal(TacticResult.Pass, await priority.TryAsync(f.Context(doom)));
        f.Clock.Fake.Advance(TimeSpan.FromSeconds(6));
        Assert.Equal(TacticVerdict.End, (await priority.TryAsync(f.Context(doom))).Verdict);
        Assert.Equal(TacticResult.Pass, await priority.TryAsync(f.Context(knight)));
        Assert.Equal(TacticVerdict.End, (await priority.TryAsync(f.Context(doom))).Verdict);
        // Nor for the next of them in turn, once the pick has passed one by: run4516 14:33:27, 30 December 2026.
        var several = new SummonerPriority(f.Monsters, f.Blacklist) { Time = f.Clock.Time };
        f.World.Monsters.Add(knight with { Id = new UnitId(77), Position = new Point(knight.Position.X, knight.Position.Y + 1) });
        Assert.Equal(TacticVerdict.End, (await several.TryAsync(f.Context(doom))).Verdict);
        Assert.Equal(TacticResult.Pass, await several.TryAsync(f.Context(doom)));
        // Not their own fight for another Oblivion Knight.
        Assert.Equal(TacticResult.Pass, await new SummonerPriority(f.Monsters, f.Blacklist).TryAsync(f.Context(knight)));
    }

    // (The Thrashers came after the fight with the Cantor had begun: run4455 20:07:20-20:07:52, 29 December 2026.)
    [Fact]
    public async Task A_fight_with_one_hardly_hurt_ends_for_one_to_kill_that_comes()
    {
        var f = new Fixture();
        var hard = Foe(1, new Point(110, 100), type: MonsterType.Unique);
        f.World.Monsters.Add(hard);
        var selector = new SummonersFirstSelector(f.Monsters) { SecondsToKill = (_, m) => m.Id == hard.Id ? 50 : 3 };
        var priority = new SummonerPriority(f.Monsters, f.Blacklist) { Time = f.Clock.Time, Selector = selector };
        Assert.Equal(TacticResult.Pass, await priority.TryAsync(f.Context(hard)));
        f.World.Monsters.Add(Foe(2, new Point(105, 100)));
        f.Clock.Fake.Advance(TimeSpan.FromSeconds(2));
        Assert.Equal(TacticResult.End("left for one they can kill sooner"), await priority.TryAsync(f.Context(hard)));
        // Not again at once, should the next pick pass the other over; and never the one to kill for the hard one.
        Assert.Equal(TacticResult.Pass, await priority.TryAsync(f.Context(hard)));
        f.Clock.Fake.Advance(TimeSpan.FromSeconds(2));
        Assert.Equal(TacticResult.Pass, await priority.TryAsync(f.Context(f.World.Monsters[1])));
    }

    [Theory]
    // Logged as the character left: 120 to 230 a second lost against 23 to 40 healed, their 825 at 30-50 %.
    [InlineData(230, 23, 412, true)]
    [InlineData(120, 40, 330, true)]
    [InlineData(200, 30, 825, true)]
    // A pack their potions keep up with, or one that takes long enough to be fought.
    [InlineData(40, 40, 400, false)]
    [InlineData(60, 23, 825, false)]
    // The Ruined Temple, 15:41: 334 a second against a Super Healing Potion's 31, their 867 at full life and four rejuvenation
    // potions in the belt (35% each, 303): with them counted the character fights on; without, the character hopped five times in 12 s.
    [InlineData(334, 31, 867, true)]
    [InlineData(334, 31, 867 + 4 * 303, false)]
    public void A_crowd_that_outpaces_their_potions_is_left_before_the_character_has_to_leave_the_game(double lost, double healed, int life, bool leaves) =>
        Assert.Equal(leaves, OutOfThePack.Outpaced(lost, healed, life));

    [GoldenTheory]
    [InlineData(CharacterClass.Sorceress, SkillId.Meteor)]
    [InlineData(CharacterClass.Druid, SkillId.Fissure)]
    public async Task After_a_teleport_a_blast_goes_where_those_coming_at_them_will_be(CharacterClass who, SkillId area)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        MainPlayer Character(int mana) => Fiery(f, mana) with
        {
            Class = who,
            Skills = new Dictionary<SkillId, SkillPoints> { [area] = new(20, 0, 0), [SkillId.Teleport] = new(1, 0, 0) }.ToFrozenDictionary(),
        };
        f.Roles.Character = Character(1000);
        var (input, motion) = (new Clicks(), new MonsterMotionTracker(f.Clock.Time));
        input.OnCast = () => f.Roles.Character = Character((f.Roles.Character.GetStat(StatId.Mana) ?? 0) - 50);
        var landings = new BlinkLandings(f.Clock.Time);
        var blast = new CrowdBlast(f.Reader, f.Monsters, motion, f.Roles.Heart, f.Mana, new AnyKey(), AttackRoles.Keys(), new FakeAim(), input, f.Clock,
            new SkillCooldowns(f.Clock.Time, () => f.Data.SkillTraits), logger: f.Lines) { Landings = landings };
        var type = MonsterType.Normal;
        async Task<bool> Coming(params int[] off)
        {
            motion.ForgetGame();
            for (var step = 0; step < 2; step++)
            {
                f.World.Monsters.Clear();
                for (var i = 0; i < off.Length; i++)
                    f.World.Monsters.Add(Foe((uint)(i + 1), new Point(100 + off[i] - 2 * step, 100 + i), type: type));
                motion.Read(f.World.Monsters);
                if (step == 0)
                    f.Clock.Fake.Advance(TimeSpan.FromMilliseconds(500));
            }

            return await blast.BeforeAttackAsync(f.Roles.Character);
        }

        // Without a hop two coming are too few for a blast.
        Assert.False(await Coming(14, 16));
        // Set down by a teleport, the two coming at them are enough, once.
        landings.Landed(f.Roles.Character.Position);
        Assert.True(await Coming(14, 16));
        Assert.Equal(1, input.RightClicks);
        Assert.Contains(f.Lines.Lines, l => l.StartsWith($"{area} after their hop, where 2 Zombie headed for them will be", StringComparison.Ordinal));
        Assert.Null(landings.Fresh(TimeSpan.FromSeconds(5)));
        // Not with one at them already: the cast holds them among them.
        f.Clock.Fake.Advance(TimeSpan.FromSeconds(5));
        landings.Landed(f.Roles.Character.Position);
        Assert.False(await Coming(4, 14));
        Assert.Equal(1, input.RightClicks);
        // Nor with a unique one so near that its blow lands before the cast and the next hop are over (Hephasto, run4244 10:16:00).
        type = MonsterType.SuperUnique;
        f.Clock.Fake.Advance(TimeSpan.FromSeconds(5));
        landings.Landed(f.Roles.Character.Position);
        Assert.False(await Coming(9, 14));
        Assert.Equal(1, input.RightClicks);
    }

    [Theory]
    // A Meteor (2.4 s down, a quarter second to leave their hands): one that runs to the landing in 1.5 s walks into it, one 5 s off
    // is not there yet: the blast follows the landing instead.
    [InlineData(2.4, 0, 1.5, true)]
    [InlineData(2.4, 0, 5, false)]
    // A Blizzard comes down at once and rains on 4 s: one there in 3 s is still hit.
    [InlineData(0, 4, 3, true)]
    [InlineData(0, 0, 1, false)]
    public void A_blast_goes_before_the_hop_only_when_the_chasers_reach_the_landing_by_the_time_it_hits(double fall, double cover, double arrives, bool before) =>
        Assert.Equal(before, CrowdBlast.BlastBeforeHop(TimeSpan.FromSeconds(fall), TimeSpan.FromSeconds(cover), TimeSpan.FromSeconds(0.25), [arrives]));

    [GoldenTheory]
    [InlineData(CharacterClass.Sorceress, SkillId.Meteor)]
    [InlineData(CharacterClass.Druid, SkillId.Fissure)]
    public async Task Chased_by_fast_ones_the_character_blasts_the_landing_before_the_hop_and_not_again_after_it(CharacterClass who, SkillId area)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        MainPlayer Character(int mana) => Fiery(f, mana) with
        {
            Class = who,
            Skills = new Dictionary<SkillId, SkillPoints> { [area] = new(20, 0, 0), [SkillId.Teleport] = new(1, 0, 0) }.ToFrozenDictionary(),
        };
        f.Roles.Character = Character(1000);
        var (input, motion) = (new Clicks(), new MonsterMotionTracker(f.Clock.Time));
        input.OnCast = () => f.Roles.Character = Character((f.Roles.Character.GetStat(StatId.Mana) ?? 0) - 50);
        var (landings, under) = (new BlinkLandings(f.Clock.Time), false);
        var blast = new CrowdBlast(f.Reader, f.Monsters, motion, f.Roles.Heart, f.Mana, new AnyKey(), AttackRoles.Keys(), new FakeAim(), input, f.Clock,
            new SkillCooldowns(f.Clock.Time, () => f.Data.SkillTraits), logger: f.Lines) { Landings = landings, InHarmsWay = _ => under };
        // Two coming at them from the side the character hops to, the landing 14 off and they beside it.
        var landing = new Point(114, 100);
        for (var step = 0; step < 2; step++)
        {
            f.World.Monsters.Clear();
            f.World.Monsters.AddRange([Foe(1, new Point(118 - 2 * step, 100)), Foe(2, new Point(118 - 2 * step, 102))]);
            motion.Read(f.World.Monsters);
            if (step == 0)
                f.Clock.Fake.Advance(TimeSpan.FromMilliseconds(500));
        }

        // None while a meteor comes down on them: out first.
        under = true;
        Assert.False(await blast.BeforeHopAsync(f.Roles.Character, landing));
        under = false;
        // None for those it does nothing to.
        var there = f.World.Monsters.ToList();
        f.World.Monsters.Clear();
        f.World.Monsters.AddRange(there.Select(m => m with { Stats = new StatList([new Stat(StatId.Life, 100), new Stat(SkillTableAttack.ResistanceOf(area) ?? StatId.FireResist, 120)]) }));
        Assert.False(await blast.BeforeHopAsync(f.Roles.Character, landing));
        Assert.Equal(0, input.RightClicks);
        f.World.Monsters.Clear();
        // Nor with a unique one on its way whose blow lands before the cast and the hop are over (Geleb Flamefinger, run4221 05:19:32).
        var boss = Foe(3, new Point(108, 100), type: MonsterType.SuperUnique);
        f.World.Monsters.AddRange([.. there, boss]);
        Assert.False(await blast.BeforeHopAsync(f.Roles.Character, landing));
        f.World.Monsters.Remove(boss);
        // Nor with two beside them by the time the hop would begin: their blows break it off (two Urdars, run4243 10:09:55).
        f.World.Monsters.Clear();
        f.World.Monsters.AddRange(there.Select((m, i) => m with { Position = new Point(104, 100 + i) }));
        Assert.False(await blast.BeforeHopAsync(f.Roles.Character, landing));
        f.World.Monsters.Clear();
        f.World.Monsters.AddRange(there);
        Assert.True(await blast.BeforeHopAsync(f.Roles.Character, landing));
        Assert.Equal(1, input.RightClicks);
        Assert.Contains(f.Lines.Lines, l => l.StartsWith($"{area} at the spot the character hops to, before the hop", StringComparison.Ordinal));
        // Set down there: that landing is seen to.
        landings.Landed(landing);
        Assert.Null(landings.Fresh(TimeSpan.FromSeconds(5)));
        // None before a hop with nobody coming.
        motion.ForgetGame();
        f.World.Monsters.Clear();
        Assert.False(await blast.BeforeHopAsync(f.Roles.Character, landing));
    }

    // (The platform by Lord De Seis's seal, walls to the left and below: into its corner, 17 from the nearest, and dead 3 s later; run4051 02:10:58, 25 December 2026.)
    [Fact]
    public void A_hop_out_does_not_land_in_a_corner_when_another_spot_has_a_way_on()
    {
        var cells = new ushort[200 * 200];
        for (var y = 0; y < 200; y++)
            for (var x = 0; x < 200; x++)
                if (x < 80 || y > 120)
                    cells[y * 200 + x] = 0xFFFF;
        var grid = new MapGrid(new MapLevel { Id = AreaId.ChaosSanctuary, Bounds = new Rect(0, 0, 40, 40), Collision = new CollisionMap(200, 200, cells) });
        var me = new Point(94, 106);
        Point[] enemies = [new(97, 103), new(98, 104), new(96, 102), new(98, 102)];
        var to = OutOfThePack.Landing(grid, me, enemies)!.Value;
        Assert.True(OutOfThePack.HasWayOn(grid, to, enemies), $"{to}");
        Assert.False(OutOfThePack.HasWayOn(grid, new Point(80, 120), enemies)); // (the corner itself)
        Assert.All(enemies, e => Assert.True(e.DistanceTo(to) >= OutOfThePack.Clear));
    }

    [Fact]
    public void A_hop_out_lands_as_far_from_the_pack_as_their_attack_still_reaches()
    {
        // (The user: "the character doesn't go very far away from them": the farthest spot from every enemy, yet in range of them.)
        var me = new Point(100, 100);
        Point[] enemies = [new(96, 100), new(97, 98), new(97, 103), new(95, 101)];
        var grid = new Fixture().Context(Foe(1, enemies[0])).Grid;
        var farthest = OutOfThePack.Landing(grid, me, enemies);
        Assert.NotNull(farthest);
        var off = enemies.Min(e => e.DistanceTo(farthest!.Value));
        Assert.True(off >= 26, $"{off:0.0} off the nearest");
        // Their attack reaching 20: as far as that, no farther, and not nearer than it need be.
        var inReach = OutOfThePack.Landing(grid, me, enemies, reach: 20);
        Assert.NotNull(inReach);
        Assert.InRange(enemies.Min(e => e.DistanceTo(inReach!.Value)), 19, 20);
    }

    [GoldenFact]
    public void A_hop_out_lands_clear_of_where_a_runner_will_be_not_of_where_it_stands()
    {
        // (Run3592 23:22:49: a landing 15 off an Urdar champion, which was 2 from them a second later.)
        var f = new Fixture(Golden.GoldenGame.Install!.Data);
        var character = ThreatAssessmentTests.Sorceress65(AreaId.ChaosSanctuary) with { Position = new Point(100, 100) };
        Monster[] pack = [Foe(1, new Point(96, 100), MonsterId.DoomKnight), Foe(2, new Point(97, 98), MonsterId.DoomKnight)];
        var grid = f.Context(pack[0]).Grid;
        var standing = OutOfThePack.Landing(grid, character.Position, [.. pack.Select(m => m.Position)], reach: 20);
        var ahead = OutOfThePack.LandingAhead(grid, character, pack, f.Monsters, reach: 20);
        Assert.NotNull(standing);
        Assert.NotNull(ahead);
        double Off(Point p) => pack.Min(m => m.Position.DistanceTo(p));
        Assert.True(Off(ahead!.Value) > Off(standing!.Value) + 3, $"{Off(ahead.Value):0.0} against {Off(standing.Value):0.0}");

        // Hemmed in so that nothing is clear of their run: the clearest of where they stand, as before, not none.
        Monster[] ring = [.. Enumerable.Range(0, 12).Select(i => Foe((uint)i + 10,
            new Point(100 + (int)(8 * Math.Cos(i * Math.PI / 6)), 100 + (int)(8 * Math.Sin(i * Math.PI / 6))), MonsterId.DoomKnight))];
        var asBefore = OutOfThePack.Landing(grid, character.Position, [.. ring.Select(m => m.Position)]);
        Assert.NotNull(asBefore);
        Assert.Equal(asBefore, OutOfThePack.LandingAhead(grid, character, ring, f.Monsters));
    }

    // (Travincal in Hell, run4218 04:35:57-04:37:01, 27 December 2026: hop after hop back to the Heirophants, who healed the Zealots, one dead in 50 s.)
    [GoldenTheory]
    [InlineData(3, true, true)] // three Zealots after the character: the priest left behind
    [InlineData(3, false, false)] // no hop, or no shot from afar: the priest first, as ever
    [InlineData(1, true, false)] // one alone is no reason
    public void One_that_heals_the_others_is_left_behind_while_faster_ones_come(int zealots, bool hops, bool left)
    {
        var f = new Fixture(Golden.GoldenGame.Install!.Data);
        var character = ThreatAssessmentTests.Sorceress65(AreaId.Travincal) with { Position = new Point(100, 100) };
        var monsters = new D2Dotnet.Automation.World.MonsterQueries(f.Reader, f.Data, f.Roles, new Lazy<D2Dotnet.Automation.World.IHurtCheck>(() => f.Roles)) { ShootsAndHops = () => hops ? character : null };
        var priest = Foe(1, new Point(116, 100), MonsterId.Heirophant);
        f.World.Monsters.Add(priest);
        for (var i = 0; i < zealots; i++)
            f.World.Monsters.Add(Foe((uint)i + 2, new Point(108, 98 + (2 * i)), MonsterId.Zealot3));
        Assert.Equal(left ? 0 : 1, monsters.KillFirstRank(priest));
        var landing = OutOfThePack.LandingAhead(f.Context(priest).Grid, character, f.World.Monsters, monsters, reach: 20);
        Assert.NotNull(landing);
        Assert.Equal(left, landing!.Value.DistanceTo(priest.Position) >= 32);
        // One that raises others goes first all the same.
        Assert.True(monsters.KillFirstRank(Foe(9, new Point(116, 100), MonsterId.Unraveler)) > 0);
    }

    [Fact]
    public void A_safe_spot_is_found_a_hop_off_or_two()
    {
        var me = new Point(100, 100);
        var grid = new Fixture().Context(Foe(1, me)).Grid;
        // A pack beside them: one hop is enough.
        Point[] near = [new(96, 100), new(97, 98)];
        Assert.True(OutOfThePack.SafeLanding(grid, me, near) is { } one && near.Min(e => e.DistanceTo(one)) >= OutOfThePack.Safe);
        // Hemmed in on every side at 8: no spot 25 clear a hop off, but one from where the hop lands.
        Point[] ring = [.. Enumerable.Range(0, 12).Select(i => new Point(100 + (int)(8 * Math.Cos(i * Math.PI / 6)), 100 + (int)(8 * Math.Sin(i * Math.PI / 6))))];
        Assert.Null(OutOfThePack.Landing(grid, me, ring, clear: OutOfThePack.Safe));
        Assert.True(OutOfThePack.SafeLanding(grid, me, ring) is { } first && OutOfThePack.Landing(grid, first, ring, clear: OutOfThePack.Safe) is not null);
    }

    [Fact]
    public void With_no_spot_out_of_range_the_hop_for_life_ends_out_of_the_archers_lines()
    {
        // A hall of 60 by 40 with a wall across it at x = 30, open at its lower end; archers in both corners of the near side and one beside them.
        var grid = Hall();
        var me = new Point(14, 20);
        Point[] archers = [new(4, 6), new(4, 34), new(20, 20)];
        Assert.Null(OutOfThePack.Landing(grid, me, archers, clear: OutOfThePack.Safe));

        var landing = OutOfThePack.SafeLanding(grid, me, archers, null, archers);

        Assert.NotNull(landing);
        Assert.DoesNotContain(archers, a => grid.IsLineClear(a, landing.Value));
        Assert.True(archers.Min(a => a.DistanceTo(landing.Value)) >= OutOfThePack.Clear);
    }

    private static MapGrid Hall()
    {
        var walls = new ushort[60 * 40];
        for (var x = 0; x < 60; x++)
            for (var y = 0; y < 40; y++)
                if (x is 0 or >= 40 || y is 0 or 39 || x == 30 && y < 34)
                    walls[y * 60 + x] = 0xFFFF;
        return new MapGrid(new MapLevel { Id = AreaId.JailLevel1, Bounds = new Rect(0, 0, 12, 8), Collision = new CollisionMap(60, 40, walls) });
    }
}
