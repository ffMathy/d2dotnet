using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Tests.Diagnostics;
using System.Globalization;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Automation.Tests.Movement;
using D2Dotnet.Automation.Tests.Session;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Files;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;

namespace D2Dotnet.Automation.Tests.Combat;

/// <summary>
/// Stage 35 of the architecture's migration: the fight of one monster (<see cref="FightEngine"/>, its
/// <see cref="FightSession"/> and <see cref="FightContext"/>) and its first tactics, moved out of the SampleBot's
/// Bot.Fight: <see cref="LightningDodge"/>, <see cref="FireStep"/>, <see cref="ImmuneTarget"/>,
/// <see cref="CurseEvasion"/>, <see cref="SummonerPriority"/>, <see cref="BossKite"/>, <see cref="DiabloBeamDodge"/>
/// and <see cref="AvoidRetaliation"/>. Each rule is checked as the old loop had it (the same limits, the same spots, the
/// same lines); the ones that ask monstats.txt (a summoner, a plain monster's notability) are golden facts.
/// </summary>
public sealed partial class FightEngineTests
{
    private static readonly Point Here = new(100, 100);

    // ---- FightEngine ----

    [Fact]
    public async Task The_tactics_are_asked_in_their_order_and_the_first_that_handles_the_tick_ends_it()
    {
        var f = new Fixture();
        var asked = new List<string>();
        var late = new Stub("late", 900, asked, TacticResult.Handled);
        var first = new Stub("first", 100, asked, TacticResult.Pass);
        var second = new Stub("second", 200, asked, TacticResult.Handled);
        var engine = f.Engine([late, first, second]);
        Assert.Equal(["first", "second", "late"], engine.Tactics.Select(t => ((Stub)t).Name));
        var (by, result) = await engine.TickAsync(f.Context(Foe(1, new Point(110, 100))));
        Assert.Same(second, by);
        Assert.Equal(TacticVerdict.Handled, result.Verdict);
        Assert.Equal(["first", "second"], asked);
        // All passing: none handled it.
        Assert.Equal((null, TacticResult.Pass), (await f.Engine([first]).TickAsync(f.Context(Foe(1, new Point(110, 100))))));
    }

    [Fact]
    public async Task A_fight_ends_killed_when_the_target_lies_dead_and_the_kind_is_no_longer_hopeless()
    {
        var f = new Fixture();
        var champion = Foe(1, new Point(110, 100), type: MonsterType.Champion);
        f.World.Monsters.Add(champion);
        f.Blacklist.NoteUnhurt(AreaId.BloodMoor, MonsterId.Zombie);
        var kill = new Stub("kill", 100, [], TacticResult.Handled)
        {
            OnTry = c =>
            {
                c.Session.Attacks++;
                f.World.Monsters.Clear();
                f.World.Corpses.Add(champion with { Stats = new StatList([new Stat(StatId.Life, 0)]) });
            },
        };
        await f.Engine([kill]).FightAsync(new UnitId(1));
        Assert.Contains(f.Lines.Lines, l => l.StartsWith("Zombie 1: killed after", StringComparison.Ordinal) && l.Contains("1 attacks", StringComparison.Ordinal));
        // (A champion is notable: pictured at the start and the end.)
        Assert.Equal(["fighting Zombie", "Zombie killed"], f.Fight.Proofs);
        Assert.Equal(2, f.Fight.Drinks); // (the survival check comes before the read that finds it dead, as it did)
        Assert.Equal(1, f.Fight.MercenaryChecks);
        Assert.Equal(1, f.Blacklist.NoteUnhurt(AreaId.BloodMoor, MonsterId.Zombie)); // (the count started again)
    }

    [GoldenFact]
    public async Task A_fight_with_no_attack_four_seconds_in_ends_as_no_shot_and_the_target_is_given_up()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.World.Monsters.Add(Foe(1, new Point(110, 100), type: MonsterType.Champion));
        var wait = new Stub("wait", 100, [], TacticResult.Handled) { OnTry = _ => f.Clock.Fake.Advance(TimeSpan.FromSeconds(1)) };
        await f.Engine([wait]).FightAsync(new UnitId(1));
        Assert.Contains(f.Lines.Lines, l => l.StartsWith("Zombie 1: no shot after", StringComparison.Ordinal) && l.EndsWith(" Spent: Stub 5000 ms in 5.", StringComparison.Ordinal));
        Assert.True(f.Blacklist.GivenUp(new UnitId(1)));
        Assert.Equal(["gave up on Zombie"], f.Fight.Screenshots);
    }

    // (A Hell Witch at 11 %, "no shot" on the way back from town: run4280 22:13:06, 27 December 2026.)
    [Fact]
    public async Task A_trip_to_town_for_potions_is_not_time_without_a_shot()
    {
        var f = new Fixture();
        var foe = Foe(1, new Point(116, 100));
        f.World.Monsters.Add(foe);
        var trips = 0;
        var trip = new PotionsWhileClear(f.Monsters, () => trips == 0, _ =>
        {
            trips++;
            f.Clock.Fake.Advance(TimeSpan.FromSeconds(30));
            return Task.FromResult(true);
        });
        var kill = new Stub("kill", 500, [], TacticResult.Handled)
        {
            OnTry = _ =>
            {
                f.World.Monsters.Clear();
                f.World.Corpses.Add(foe with { Stats = new StatList([new Stat(StatId.Life, 0)]) });
            },
        };
        await f.Engine([trip, kill]).FightAsync(new UnitId(1));
        Assert.Equal(1, trips);
        Assert.Contains(f.Lines.Lines, l => l.StartsWith("Zombie 1: killed after", StringComparison.Ordinal));
        Assert.False(f.Blacklist.GivenUp(new UnitId(1)));
    }

    // (Baal Subject 5, left alone for a minute at 46 % and striking the character all the while: run3936 17:47:55.)
    [Theory]
    [InlineData(20, false)]
    [InlineData(2, true)]
    public async Task One_worn_down_when_the_time_is_out_is_not_given_up_on(int taken, bool givenUp)
    {
        var f = new Fixture();
        f.World.Monsters.Add(Foe(1, new Point(110, 100), type: MonsterType.Champion, life: Monster.FullLife));
        var left = 100;
        var shoot = new Stub("shoot", 100, [], TacticResult.Handled)
        {
            OnTry = c =>
            {
                c.Session.Attacks++;
                if (c.Session.Attacks == 1)
                    left -= taken;
                f.World.Monsters[0] = Foe(1, new Point(110, 100), type: MonsterType.Champion, life: Monster.FullLife * left / 100);
                f.Clock.Fake.Advance(TimeSpan.FromSeconds(1));
            },
        };
        await f.Engine([shoot]).FightAsync(new UnitId(1));
        Assert.Contains(f.Lines.Lines, l => l.StartsWith("Zombie 1: gave up after", StringComparison.Ordinal));
        Assert.Equal(givenUp, f.Blacklist.GivenUp(new UnitId(1)));
    }

    // (A cold mage raised by the mummies as fast as it fell, stood by for 8 s each time: run4694 16:42:26, 2 January 2027.)
    [Fact]
    public async Task One_given_up_on_and_then_killed_is_fought_when_it_is_raised_again()
    {
        var f = new Fixture();
        var mage = Foe(1, new Point(110, 100));
        f.World.Monsters.Add(mage);
        f.Blacklist.GiveUpWithoutShot(new UnitId(1), TimeSpan.FromMinutes(1));
        Assert.True(f.Blacklist.GivenUp(new UnitId(1)));
        var kill = new Stub("kill", 100, [], TacticResult.Handled)
        {
            OnTry = _ =>
            {
                f.World.Monsters.Clear();
                f.World.Corpses.Add(mage with { Stats = new StatList([new Stat(StatId.Life, 0)]) });
            },
        };
        await f.Engine([kill]).FightAsync(new UnitId(1));
        Assert.Contains(f.Lines.Lines, l => l.StartsWith("Zombie 1: killed after", StringComparison.Ordinal));
        Assert.False(f.Blacklist.GivenUp(new UnitId(1)));
    }

    [Fact]
    public async Task A_tactic_that_ends_the_fight_gives_its_outcome()
    {
        var f = new Fixture();
        f.World.Monsters.Add(Foe(1, new Point(110, 100), type: MonsterType.Champion));
        await f.Engine([new Stub("end", 100, [], TacticResult.End("left for a summoner"))]).FightAsync(new UnitId(1));
        Assert.Contains(f.Lines.Lines, l => l.StartsWith("Zombie 1: left for a summoner after", StringComparison.Ordinal));
        Assert.False(f.Blacklist.GivenUp(new UnitId(1))); // (only a give-up or no shot is left for a minute)
    }

    // (An Oblivion Knight out of reach, a Storm Caster in range left for another knight, and turned to again, six times in a second; run4031 22:25:09.)
    [Theory]
    [InlineData(MonsterType.Normal, 1, false)]
    [InlineData(MonsterType.SuperUnique, 5, true)] // a boss's own fight goes on
    public async Task A_fight_aside_left_for_a_curser_ends_the_one_it_was_part_of(MonsterType type, int asides, bool ofABoss)
    {
        var f = new Fixture();
        f.World.Monsters.AddRange([Foe(1, new Point(130, 100), type: type), Foe(2, new Point(108, 100))]);
        var inner = new List<bool>();
        var tactic = new ByTarget(c =>
        {
            if (c.Target.Id == new UnitId(1))
                return TacticResult.End("another in range");
            inner.Add(c.Session.AsideFromABoss);
            return TacticResult.End(SummonerPriority.ForACurser);
        });
        await f.Engine([tactic]).FightAsync(new UnitId(1));
        Assert.Equal(Enumerable.Repeat(ofABoss, asides), inner);
    }

    // (A Brute at 92 % of its life left alone for a minute, its 12 s gone on three others: run4123 23:38:12, 25 December 2026.)
    [Theory]
    [InlineData(5, false)]
    [InlineData(1, true)] // a second on another: its own time ran out
    public async Task One_whose_time_went_to_others_is_not_given_up_on(int secondsOnTheOther, bool givenUp)
    {
        var f = new Fixture();
        f.World.Monsters.AddRange([Foe(1, new Point(130, 100)), Foe(2, new Point(108, 100))]);
        var others = 0;
        var tactic = new ByTarget(c =>
        {
            if (c.Target.Id == new UnitId(2))
            {
                f.Clock.Fake.Advance(TimeSpan.FromSeconds(secondsOnTheOther));
                return TacticResult.End("ran off");
            }

            if (others < 2)
            {
                others++;
                return TacticResult.End("another in range");
            }

            c.Session.Attacks++;
            f.Clock.Fake.Advance(TimeSpan.FromSeconds(1));
            return TacticResult.Handled;
        });
        await f.Engine([tactic]).FightAsync(new UnitId(1));
        Assert.Equal(2, others);
        Assert.Equal(givenUp, f.Blacklist.GivenUp(new UnitId(1)));
    }

    [Fact]
    public async Task A_fight_of_one_not_there_ends_lost_at_once()
    {
        var f = new Fixture();
        var asked = new List<string>();
        await f.Engine([new Stub("any", 100, asked, TacticResult.Handled)]).FightAsync(new UnitId(7));
        Assert.Empty(asked);
        Assert.Contains(f.Lines.Lines, l => l.StartsWith("? 7: lost after", StringComparison.Ordinal));
        Assert.Contains("fighting ?", f.Reporter.Told);
    }

    [GoldenFact]
    public async Task A_plain_monster_is_not_pictured_and_a_summoner_is()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.World.Monsters.Add(Foe(1, new Point(110, 100)));
        await f.Engine([new Stub("end", 100, [], TacticResult.End("gave up"))]).FightAsync(new UnitId(1));
        Assert.Empty(f.Fight.Proofs);
        f.World.Monsters.Add(Foe(2, new Point(110, 100), kind: MonsterId.FallenShaman));
        await f.Engine([new Stub("end", 100, [], TacticResult.End("gave up"))]).FightAsync(new UnitId(2));
        Assert.Equal(["fighting FallenShaman", "FallenShaman gave up"], f.Fight.Proofs);
    }

    // (A minute each, nine monsters at arm's length, the character at full mana: run4122 23:17:42-23:26:48, 25 December 2026.)
    [Theory]
    [InlineData("gave up", true)]
    [InlineData("not from here", false)]
    public async Task One_that_only_the_spot_keeps_from_harm_is_fought_again_after_another(string outcome, bool stillLeft)
    {
        var f = new Fixture();
        f.World.Monsters.Add(Foe(1, new Point(103, 100)));
        await f.Engine([new Stub("end", 100, [], TacticResult.End(outcome))]).FightAsync(new UnitId(1));
        Assert.True(f.Blacklist.GivenUp(new UnitId(1)));
        await f.Clock.DelayAsync(FightEngine.AnotherMeanwhile, "Test");
        Assert.Equal(stillLeft, f.Blacklist.GivenUp(new UnitId(1)));
    }

    [GoldenTheory]
    [InlineData("The Countess", "The Countess")]
    [InlineData("The Feature Creep", "Hephasto The Armorer")] // (the table's key for them)
    [InlineData("Siege Boss", "Shenk the Overseer")]
    public async Task A_super_unique_is_told_by_the_name_the_game_shows(string key, string name)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var row = f.Data.SuperUniques.First(s => s.Code == key).Index;
        f.World.Monsters.Add(Foe(1, new Point(110, 100), type: MonsterType.SuperUnique) with { SuperUniqueId = row });
        await f.Engine([new Stub("end", 100, [], TacticResult.End("ran off"))]).FightAsync(new UnitId(1));
        Assert.Contains($"fighting {name}", f.Reporter.Told);
        Assert.Contains(f.Lines.Lines, l => l.StartsWith($"{name} 1: ran off", StringComparison.Ordinal));
    }

    // ---- LightningDodge, FireStep, ImmuneTarget ----

    [Fact]
    public async Task Lightning_at_them_is_dodged_up_to_forty_times_a_fight()
    {
        var f = new Fixture();
        f.World.Missiles.Add(new Missile { Id = new UnitId(1), Name = "chargedbolt", Position = new Point(102, 100), Element = "ltng", Velocity = 20 });
        var tactic = new LightningDodge(f.Hazards);
        var context = f.Context(Foe(9, new Point(110, 100)));
        Assert.Equal(TacticResult.Handled, (await tactic.TryAsync(context)));
        Assert.Equal(1, context.Session.LightningDodges);
        Assert.Single(f.Movement.Escapes);
        context.Session.LightningDodges = 40;
        f.Clock.Fake.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(TacticResult.Pass, (await tactic.TryAsync(context)));
        Assert.Single(f.Movement.Escapes);
    }

    // (Back through the portal to Diablo, out to 12 off them and in again through the beam: run3967 00:34:41, 24 December 2026.)
    [Fact]
    public async Task One_who_fights_at_arms_length_goes_in_to_a_boss_not_out_of_its_lightning()
    {
        var f = new Fixture();
        f.World.Missiles.Add(new Missile { Id = new UnitId(1), Name = "diablight", Position = new Point(102, 100), Element = "ltng", Velocity = 20 });
        var phase = Profiles.Hammerdin.Phases[^1];
        var hammers = new CharacterProfileProvider([Profiles.WarCryBarb with { Class = f.Roles.Heart.Player().Class, Style = phase.Style, Skills = phase.Skills }]);
        var boss = f.Context(Foe(9, new Point(108, 100), MonsterId.Diablo, MonsterType.Unique));
        Assert.Equal(TacticResult.Pass, await new LightningDodge(f.Hazards) { Profiles = hammers }.TryAsync(boss));
        Assert.Empty(f.Movement.Escapes);
        // Nor does one whose spell reaches a few steps only leave it.
        Assert.Equal(TacticResult.Pass, await new LightningDodge(f.Hazards).TryAsync(f.Context(Foe(9, new Point(108, 100), MonsterId.Diablo, MonsterType.Unique), 4)));
        // One who shoots leaves its way, and so does the other out of a plain monster's.
        Assert.Equal(TacticResult.Handled, await new LightningDodge(f.Hazards).TryAsync(boss));
        f.Clock.Fake.Advance(TimeSpan.FromSeconds(30));
        Assert.Equal(TacticResult.Handled, await new LightningDodge(f.Hazards) { Profiles = hammers }.TryAsync(f.Context(Foe(8, new Point(108, 100)))));
    }

    // (Off from the High Council's lightning and hydras, resisted at the cap, for 2 s at a time: run4135 02:00:51 and 02:01:24, 26 December 2026.)
    [Theory]
    [InlineData(75, 6, false)]
    [InlineData(0, 6, true)]
    [InlineData(75, 20, true)]
    public async Task One_who_fights_at_arms_length_stays_with_monsters_there_through_lightning_they_resist(int resist, int off, bool leaves)
    {
        var f = new Fixture();
        f.World.Missiles.Add(new Missile { Id = new UnitId(1), Name = "chargedbolt", Position = new Point(102, 100), Element = "ltng", Velocity = 20 });
        f.Roles.Character = f.Roles.Character with { Stats = new StatList([.. f.Roles.Character.Stats, new Stat(StatId.LightningResist, resist)]) };
        var phase = Profiles.Hammerdin.Phases[^1];
        var hammers = new CharacterProfileProvider([Profiles.WarCryBarb with { Class = f.Roles.Heart.Player().Class, Style = phase.Style, Skills = phase.Skills }]);
        var hazards = new HazardService(f.Reader, f.Roles.Heart, f.Roles, f.Movement, f.Reporter, f.Clock, null, hammers) { Monsters = f.Monsters };
        var foe = Foe(9, new Point(100 + off, 100));
        f.World.Monsters.Add(foe);
        Assert.Equal(leaves ? TacticResult.Handled : TacticResult.Pass, await new LightningDodge(hazards) { Profiles = hammers }.TryAsync(f.Context(foe)));
    }

    // (At 48 % six ways out of the sparks of Infector's Venom Lords in 36 s: run4390 00:10:40, 29 December 2026.)
    [Theory]
    [InlineData(7, 48, MonsterMod.LightningEnchanted, false)]
    [InlineData(7, 10, MonsterMod.LightningEnchanted, true)]
    [InlineData(7, 48, MonsterMod.ColdEnchanted, true)] // (no sparks: what comes is a caster's bolt)
    [InlineData(25, 48, MonsterMod.LightningEnchanted, true)] // (one who casts from afar has no need to stand there)
    public async Task One_who_casts_from_close_by_stands_the_sparks_of_a_lightning_enchanted_one(int reach, int resist, MonsterMod mod, bool leaves)
    {
        var f = new Fixture();
        f.World.Missiles.Add(new Missile { Id = new UnitId(1), Name = "lightunique", Position = new Point(102, 100), Element = "ltng", Velocity = 20 });
        f.Roles.Character = f.Roles.Character with { Stats = new StatList([.. f.Roles.Character.Stats, new Stat(StatId.LightningResist, resist)]) };
        var foe = Foe(9, new Point(106, 100), type: MonsterType.Minion, mods: [(int)mod]);
        f.World.Monsters.Add(foe);
        Assert.Equal(leaves ? TacticResult.Handled : TacticResult.Pass, await new LightningDodge(f.Hazards).TryAsync(f.Context(foe, reach)));
    }

    // (A Druid whose Tornado reaches 7, out of the High Council's lightning and hydras for 15.9 s without an attack: run4357 15:49:08, 28 December 2026.)
    [Theory]
    [InlineData(true, 75, 6, false)]
    [InlineData(true, 0, 6, true)]
    [InlineData(true, 75, 20, true)]
    [InlineData(false, 75, 6, true)] // (one who casts from afar leaves it)
    public async Task One_who_has_to_come_close_to_cast_stays_through_lightning_they_resist(bool close, int resist, int off, bool leaves)
    {
        var f = new Fixture();
        f.World.Missiles.Add(new Missile { Id = new UnitId(1), Name = "chargedbolt", Position = new Point(102, 100), Element = "ltng", Velocity = 20 });
        f.Roles.Character = f.Roles.Character with { Stats = new StatList([.. f.Roles.Character.Stats, new Stat(StatId.LightningResist, resist)]) };
        var hazards = new HazardService(f.Reader, f.Roles.Heart, f.Roles, f.Movement, f.Reporter, f.Clock) { Monsters = f.Monsters, ComesClose = _ => close };
        var foe = Foe(9, new Point(100 + off, 100));
        f.World.Monsters.Add(foe);
        Assert.Equal(leaves ? TacticResult.Handled : TacticResult.Pass, await new LightningDodge(hazards).TryAsync(f.Context(foe)));
    }

    [Fact]
    public async Task Fire_under_them_is_stepped_out_of_up_to_thirty_times_a_fight()
    {
        var f = new Fixture();
        var tactic = new FireStep(f.Hazards);
        var context = f.Context(Foe(9, new Point(110, 100)));
        Assert.Equal(TacticResult.Pass, (await tactic.TryAsync(context)));
        f.World.Missiles.Add(new Missile { Id = new UnitId(1), Name = "flamefront", Position = new Point(101, 100), IsGroundFire = true, Element = "fire" });
        Assert.Equal(TacticResult.Handled, (await tactic.TryAsync(context)));
        Assert.Equal(1, context.Session.FireSteps);
        context.Session.FireSteps = 30;
        Assert.Equal(TacticResult.Pass, (await tactic.TryAsync(context)));
    }

    [Fact]
    public async Task A_target_the_character_cannot_hurt_ends_the_fight_as_immune()
    {
        var f = new Fixture();
        var tactic = new ImmuneTarget(f.Monsters);
        Assert.Equal(TacticResult.Pass, (await tactic.TryAsync(f.Context(Foe(1, new Point(110, 100))))));
        f.Roles.Unhurt.Add(new UnitId(2));
        Assert.Equal(TacticResult.End("immune to every attack"), (await tactic.TryAsync(f.Context(Foe(2, new Point(110, 100))))));
    }

    // ---- CurseEvasion ----

    // (Until 2026-12-14 the character waited 12 s with none close, and hopped off a single one up to eight times a fight.)
    [Fact]
    public async Task Cursed_with_none_or_only_two_close_the_character_fights_on()
    {
        var f = new Fixture();
        f.Roles.Character = f.Roles.Character with { States = [StateId.AmplifyDamage] };
        var tactic = f.Curse();
        var context = f.Context(Foe(1, new Point(130, 100)));
        Assert.Equal(TacticResult.Pass, await tactic.TryAsync(context));
        f.World.Monsters.AddRange([Foe(1, new Point(105, 100)), Foe(2, new Point(106, 100))]);
        Assert.Equal(TacticResult.Pass, await tactic.TryAsync(context));
        Assert.Empty(f.Clock.Waits);
        Assert.Empty(f.Movement.Blinks);
    }

    [Fact]
    public async Task Cursed_in_a_crowd_the_character_hops_clear_of_them_all_and_again_only_when_caught()
    {
        var f = new Fixture();
        f.Roles.Character = f.Roles.Character with { States = [StateId.LowerResist] };
        f.World.Monsters.AddRange([Foe(1, new Point(105, 100)), Foe(2, new Point(106, 102)), Foe(3, new Point(105, 98))]);
        var tactic = f.Curse();
        var context = f.Context(f.World.Monsters[0]);
        // No mana for it: the fight goes on, and the hop is still theirs.
        f.Movement.Blink = false;
        Assert.Equal(TacticResult.Pass, await tactic.TryAsync(context));
        f.Movement.Blink = true;
        Assert.Equal(TacticResult.Handled, await tactic.TryAsync(context));
        var to = Assert.Single(f.Movement.Blinks);
        Assert.All(f.World.Monsters, m => Assert.True(to.Point.DistanceTo(m.Position) >= OutOfThePack.Clear));
        Assert.InRange(to.Point.DistanceTo(Here), 10, OutOfThePack.Reach);
        Assert.True(to.Quick && to.Fleeing);
        Assert.Contains(f.CurseLines.Lines, l => l.StartsWith("Cursed (LowerResist) with 3 monsters within 14: hopped out of them, 1 of 3 times this curse", StringComparison.Ordinal));
        // They come after them, in the next fight too: the character shoots.
        f.Clock.Fake.Advance(TimeSpan.FromSeconds(10));
        var beside = f.World.Monsters.ToList();
        f.World.Monsters.Clear();
        f.World.Monsters.AddRange([Foe(1, new Point(110, 100)), Foe(2, new Point(111, 102)), Foe(3, new Point(105, 98))]);
        Assert.Equal(TacticResult.Pass, await tactic.TryAsync(f.Context(f.World.Monsters[1])));
        // Two and more right beside them, the curse still on: off again, three hops a curse at the most. (run4064 05:54:32, 25 December 2026.)
        f.World.Monsters.Clear();
        f.World.Monsters.AddRange(beside);
        Assert.Equal(TacticResult.Handled, await tactic.TryAsync(f.Context(f.World.Monsters[0])));
        Assert.Equal(TacticResult.Handled, await tactic.TryAsync(f.Context(f.World.Monsters[0])));
        Assert.Equal(TacticResult.Pass, await tactic.TryAsync(f.Context(f.World.Monsters[0])));
        // Off them, and cursed again: another hop. So too when the character was not seen free of it between two fights.
        f.Roles.Character = f.Roles.Character with { States = [] };
        Assert.Equal(TacticResult.Pass, await tactic.TryAsync(f.Context(f.World.Monsters[0])));
        f.Roles.Character = f.Roles.Character with { States = [StateId.AmplifyDamage] };
        Assert.Equal(TacticResult.Handled, await tactic.TryAsync(f.Context(f.World.Monsters[0])));
        f.Clock.Fake.Advance(TimeSpan.FromSeconds(60));
        Assert.Equal(TacticResult.Handled, await tactic.TryAsync(f.Context(f.World.Monsters[0])));
    }

    [Fact]
    public async Task Cursed_with_no_landing_clear_of_the_crowd_the_character_fights_on()
    {
        var f = new Fixture();
        f.Roles.Character = f.Roles.Character with { States = [StateId.Decrepify] };
        // (They stand all round them, 10 apart, as far as a hop goes.)
        for (var x = 70; x <= 130; x += 10)
        {
            for (var y = 70; y <= 130; y += 10)
                f.World.Monsters.Add(Foe((uint)(x * 1000 + y), new Point(x, y)));
        }

        Assert.Equal(TacticResult.Pass, await f.Curse().TryAsync(f.Context(f.World.Monsters[0])));
        Assert.Empty(f.Movement.Blinks);
    }

    [Fact]
    public async Task A_curse_in_town_is_not_evaded()
    {
        var f = new Fixture();
        f.Roles.KnownAct = new GeneratedAct { Levels = [new MapLevel { Id = AreaId.RogueEncampment }, new MapLevel { Id = AreaId.BloodMoor }] };
        f.Roles.Character = f.Roles.Character with { States = [StateId.AmplifyDamage], Area = AreaId.RogueEncampment };
        Assert.Equal(TacticResult.Pass, (await f.Curse().TryAsync(f.Context(Foe(1, new Point(130, 100))))));
    }

    // ---- SummonerPriority ----

    [GoldenFact]
    public async Task A_summoner_with_a_clear_shot_ends_the_fight_of_another()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var fallen = Foe(1, new Point(104, 100), kind: MonsterId.Fallen);
        var shaman = Foe(2, new Point(100, 110), kind: MonsterId.FallenShaman);
        f.World.Monsters.AddRange([fallen, shaman]);
        var tactic = new SummonerPriority(f.Monsters, f.Blacklist);
        Assert.Equal(TacticResult.End("left for a summoner"), (await tactic.TryAsync(f.Context(fallen))));
        // Not from the summoner itself, a unique, or when the summoner is given up on, or one stands in the line to it.
        Assert.Equal(TacticResult.Pass, (await tactic.TryAsync(f.Context(shaman))));
        Assert.Equal(TacticResult.Pass, (await tactic.TryAsync(f.Context(fallen with { Type = MonsterType.Unique }))));
        f.World.Monsters.Add(Foe(3, new Point(100, 105), kind: MonsterId.Fallen));
        Assert.Equal(TacticResult.Pass, (await tactic.TryAsync(f.Context(fallen))));
        f.World.Monsters.RemoveAt(2);
        f.Blacklist.GiveUp(shaman.Id, TimeSpan.FromMinutes(1));
        Assert.Equal(TacticResult.Pass, (await tactic.TryAsync(f.Context(fallen))));
    }

    // ---- BossKite ----

    // (Talic fled from to 16 off, and Korlic beside the landing: the Ancients in Hell, 27 December 2026.)
    [Fact]
    public async Task The_hop_from_one_boss_lands_clear_of_the_other_too()
    {
        var f = new Fixture();
        f.Movement.Blink = true;
        var (near, other) = (Foe(1, new Point(105, 100), type: MonsterType.SuperUnique), Foe(2, new Point(88, 100), type: MonsterType.SuperUnique));
        f.World.Monsters.AddRange([near, other]);
        Assert.Equal(TacticResult.Handled, await new BossKite(f.Monsters, f.Movement, f.Roles.Heart, f.Reporter, f.Lines).TryAsync(f.Context(near)));
        var landing = Assert.Single(f.Movement.Moves).CastTo!.Value;
        Assert.All([near, other], b => Assert.True(landing.DistanceTo(b.Position) >= 16, $"{landing} is {landing.DistanceTo(b.Position):0.#} off {b.Position}"));
    }

    [Fact]
    public async Task A_boss_within_seven_is_moved_away_from_teleporting_far_off()
    {
        var f = new Fixture();
        var boss = Foe(1, new Point(105, 100), type: MonsterType.SuperUnique);
        f.World.Monsters.Add(boss);
        var tactic = new BossKite(f.Monsters, f.Movement, f.Roles.Heart, f.Reporter, f.Lines);
        var context = f.Context(boss);
        Assert.Equal(TacticResult.Handled, (await tactic.TryAsync(context)));
        var move = Assert.Single(f.Movement.Moves);
        Assert.True(move.To.DistanceTo(boss.Position) >= 11);
        Assert.True(move.CastTo!.Value.DistanceTo(boss.Position) >= 16);
        Assert.True(move.Fleeing);
        Assert.False(move.Quick);
        // (Walked: the line said before the walk, and the step.)
        Assert.Contains(f.Lines.Lines, l => l.StartsWith("Zombie at 5: walking to", StringComparison.Ordinal));
        Assert.Contains("away from the boss, fighting Zombie", f.Reporter.Told);
        Assert.Equal(1, context.Session.BossKites);
        // A plain monster that close, or forty moves done: not this rule.
        context.Session.BossKites = 40;
        Assert.Equal(TacticResult.Pass, (await tactic.TryAsync(context)));
        f.World.Monsters[0] = boss with { Type = MonsterType.Normal };
        Assert.Equal(TacticResult.Pass, (await tactic.TryAsync(f.Context(f.World.Monsters[0]))));
    }

    [Fact]
    public async Task A_boss_behind_a_shut_door_is_not_moved_away_from()
    {
        var f = new Fixture();
        var boss = Foe(1, new Point(105, 100), type: MonsterType.SuperUnique);
        f.World.Monsters.Add(boss);
        var tactic = new BossKite(f.Monsters, f.Movement, f.Roles.Heart, f.Reporter, f.Lines) { ShutDoor = (_, to) => to == boss.Position };
        Assert.Equal(TacticResult.Pass, await tactic.TryAsync(f.Context(boss)));
        Assert.Empty(f.Movement.Moves);
    }

    // (Osmund at 5 mana, walking off from Blood Raven for a single cast, run3894, 23 December 2026.)
    [Theory]
    [InlineData(MonsterId.BloodRaven, false)]
    [InlineData(MonsterId.Andariel, true)]
    public async Task With_mana_for_one_cast_at_most_only_an_act_boss_is_moved_away_from(MonsterId who, bool moves)
    {
        var f = new Fixture();
        var boss = Foe(1, new Point(105, 100), type: MonsterType.SuperUnique) with { Class = who };
        f.World.Monsters.Add(boss);
        await new BossKite(f.Monsters, f.Movement, f.Roles.Heart, f.Reporter, f.Lines) { Dry = _ => true }.TryAsync(f.Context(boss));
        Assert.Equal(moves ? 1 : 0, f.Movement.Moves.Count);
    }

    // (Duriel beside Osmund for a whole fight with the golem 5 off Duriel; run3906 09:54:13, 23 December 2026.)
    [Fact]
    public async Task A_boss_that_comes_along_on_each_walk_away_is_stood_up_to_after_two()
    {
        var f = new Fixture();
        f.Movement.Blink = false;
        var boss = Foe(1, new Point(105, 100), type: MonsterType.Unique);
        f.World.Monsters.Add(boss);
        var tactic = new BossKite(f.Monsters, f.Movement, f.Roles.Heart, f.Reporter, f.Lines);
        var context = f.Context(boss);
        for (var walk = 0; walk < 3; walk++)
            Assert.Equal(TacticResult.Handled, await tactic.TryAsync(context));
        Assert.Equal(TacticResult.Pass, await tactic.TryAsync(context));
        // Two casts thrown after each: it is left behind, and walked away from again.
        var held = f.Context(boss);
        for (var walk = 0; walk < 6; walk++, held.Session.Attacks += 2)
            Assert.Equal(TacticResult.Handled, await tactic.TryAsync(held));
    }

    // (Diablo, and the portal 1.7 s away when it was wanted: run3924 15:09:13, 23 December 2026.)
    [Fact]
    public async Task On_foot_the_step_away_from_a_boss_goes_beside_their_own_portal_when_it_is_clear()
    {
        var f = new Fixture();
        f.Movement.Blink = false;
        var boss = Foe(1, new Point(105, 100), type: MonsterType.Unique);
        f.World.Monsters.Add(boss);
        var home = new Point(100, 118);
        await new BossKite(f.Monsters, f.Movement, f.Roles.Heart, f.Reporter, f.Lines) { Portal = _ => home }.TryAsync(f.Context(boss));
        Assert.True(f.Movement.Moves[^1].To.DistanceTo(home) <= BossKite.BesidePortal);
        // The boss beside the portal: away from it as without one.
        var beside = new Point(104, 100);
        await new BossKite(f.Monsters, f.Movement, f.Roles.Heart, f.Reporter, f.Lines) { Portal = _ => beside }.TryAsync(f.Context(boss));
        Assert.True(f.Movement.Moves[^1].To.DistanceTo(boss.Position) >= 11);
    }

    // (Five Tainted round Ysmira, a Sorceress on foot, and 2 s of walking into them: run3981 08:03:01, 24 December 2026.)
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task Ringed_by_its_pack_a_boss_is_not_walked_away_from_on_foot(bool teleport, bool moves)
    {
        var f = new Fixture();
        f.Movement.Blink = teleport;
        var boss = Foe(1, new Point(103, 100), type: MonsterType.Unique);
        f.World.Monsters.Add(boss);
        uint id = 2;
        foreach (var (x, y) in new[] { (3, 3), (0, 3), (-3, 3), (-3, 0), (-3, -3), (0, -3), (3, -3) })
            f.World.Monsters.Add(Foe(id++, new Point(100 + x, 100 + y)));
        Assert.Equal(moves ? TacticResult.Handled : TacticResult.Pass, await new BossKite(f.Monsters, f.Movement, f.Roles.Heart, f.Reporter, f.Lines).TryAsync(f.Context(boss)));
        Assert.Equal(moves ? 1 : 0, f.Movement.Moves.Count);
    }

    [Fact]
    public void A_way_is_open_when_it_leads_up_against_no_monster()
    {
        IReadOnlyList<Point> way = [.. Enumerable.Range(0, 10).Select(i => new Point(100 + i, 100))];
        Assert.True(OpenWay.Past(way, []));
        Assert.False(OpenWay.Past(way, [Foe(1, new Point(105, 101))]));
        Assert.True(OpenWay.Past(way, [Foe(1, new Point(105, 104))]));
        // One already beside them, behind: walked off from.
        Assert.True(OpenWay.Past(way, [Foe(1, new Point(99, 100))]));
    }

    // (Izual at arm's length for 103 s, run3869, 22 December 2026: their build's reach was too short for the rule.)
    [Fact]
    public async Task A_Druid_who_casts_Fissure_steps_back_from_a_boss_too_and_one_with_Tornado_stays()
    {
        foreach (var phase in D2Dotnet.Automation.Characters.Profiles.WindDruid.Phases)
        {
            var f = new Fixture();
            var boss = Foe(1, new Point(102, 100), type: MonsterType.SuperUnique);
            f.World.Monsters.Add(boss);
            var context = f.Context(boss, reach: phase.Style.CastRange);
            var result = await new BossKite(f.Monsters, f.Movement, f.Roles.Heart, f.Reporter, f.Lines).TryAsync(context);
            // (A whirlwind wanders: from as far as a boss is kept off, none hits.)
            if (phase.When == SkillId.Tornado)
            {
                Assert.Equal(TacticResult.Pass, result);
                Assert.Empty(f.Movement.Moves);
                continue;
            }

            Assert.Equal(TacticResult.Handled, result);
            Assert.InRange(Assert.Single(f.Movement.Moves).To.DistanceTo(boss.Position), 11, phase.Style.CastRange);
        }
    }

    [Fact]
    public async Task A_teleport_away_from_a_boss_goes_back_the_way_the_character_came()
    {
        var f = new Fixture();
        var boss = Foe(1, new Point(105, 100), type: MonsterType.Unique);
        f.World.Monsters.Add(boss);
        f.Movement.Kind = MobilityKind.Blink;
        var context = f.Context(boss);
        var walked = new WalkedGround();
        walked.Note(context.Player.Area, new Point(100, 135));
        walked.Note(context.Player.Area, context.Player.Position);
        Assert.Equal(TacticResult.Handled, await new BossKite(f.Monsters, f.Movement, f.Roles.Heart, f.Reporter, f.Lines) { Walked = walked }.TryAsync(context));
        var to = Assert.Single(f.Movement.Moves).CastTo!.Value;
        Assert.True(walked.Knows(context.Player.Area, to), $"{to}");
        Assert.True(to.DistanceTo(boss.Position) >= 16);
    }

    [Fact]
    public async Task A_teleport_away_from_a_boss_is_logged_after_it()
    {
        var f = new Fixture();
        var boss = Foe(1, new Point(105, 100), type: MonsterType.Unique);
        f.World.Monsters.Add(boss);
        f.Movement.Kind = MobilityKind.Blink;
        Assert.Equal(TacticResult.Handled, (await new BossKite(f.Monsters, f.Movement, f.Roles.Heart, f.Reporter, f.Lines).TryAsync(f.Context(boss))));
        Assert.Contains(f.Lines.Lines, l => l.StartsWith("Zombie at 5: teleported to", StringComparison.Ordinal));
    }

    // ---- OutOfThePack, and a boss's guards first ----

    [GoldenFact]
    public async Task A_pack_round_them_with_a_boss_about_is_hopped_out_of_and_the_fight_ended()
    {
        var f = new Fixture(Golden.GoldenGame.Install!.Data);
        var boss = Foe(1, new Point(106, 100), type: MonsterType.Unique);
        f.World.Monsters.AddRange([boss, Foe(2, new Point(103, 100)), Foe(3, new Point(100, 103)), Foe(4, new Point(103, 103))]);
        f.Movement.Kind = MobilityKind.Blink;
        var landed = 0;
        var tactic = new OutOfThePack(f.Monsters, f.Movement, f.Reporter, f.Clock, f.Lines) { LandedClear = () => landed++ };
        var context = f.Context(boss);
        Assert.Equal(TacticVerdict.End, (await tactic.TryAsync(context)).Verdict);
        Assert.Equal(1, landed);
        var move = Assert.Single(f.Movement.Blinks).Item1;
        Assert.All(f.World.Monsters, m => Assert.True(move.DistanceTo(m.Position) >= OutOfThePack.Clear));
        Assert.True(move.DistanceTo(new Point(100, 100)) <= OutOfThePack.Reach);
        // Not again at once, and not for two.
        Assert.Equal(TacticResult.Pass, await tactic.TryAsync(context));
        f.World.Monsters.RemoveRange(2, 2);
        Assert.Equal(TacticResult.Pass, await new OutOfThePack(f.Monsters, f.Movement, f.Reporter, f.Clock, f.Lines).TryAsync(context));
    }

    // Nightmare's Doom Knights and a fire sorceress: they are never thinned out, so out at once, at full life, no boss about.
    [GoldenTheory]
    [InlineData(true, 3, 1)]
    [InlineData(true, 2, 0)]
    [InlineData(false, 3, 0)]
    public async Task Three_the_character_cannot_hurt_round_them_are_hopped_out_of_at_full_life(bool immune, int count, int hops)
    {
        var f = new Fixture(Golden.GoldenGame.Install!.Data);
        f.World.Monsters.AddRange(Enumerable.Range(1, count).Select(i => Foe((uint)i, new Point(102 + i, 100))));
        if (immune)
            f.World.Monsters.ForEach(m => f.Roles.Unhurt.Add(m.Id));
        f.Movement.Kind = MobilityKind.Blink;
        await new OutOfThePack(f.Monsters, f.Movement, f.Reporter, f.Clock, f.Lines).TryAsync(f.Context(Foe(9, new Point(115, 100))));
        Assert.Equal(hops, f.Movement.Blinks.Count);
    }

    // (Among Lord De Seis's Doom Knights with no landing 13 clear of all, and stood casting from 49 % to 5 %: run4055 03:04:07, 25 December 2026.)
    [GoldenTheory]
    [InlineData(CharacterClass.Sorceress, 50, 1)]
    [InlineData(CharacterClass.Assassin, 50, 1)]
    [InlineData(CharacterClass.Sorceress, 95, 0)]
    public async Task Hurt_among_those_the_character_cannot_hurt_the_clearest_landing_there_is_will_do(CharacterClass who, int life, int hops)
    {
        var f = new Fixture(Golden.GoldenGame.Install!.Data);
        f.Roles.Character = f.Roles.Character with
        {
            Class = who, Stats = new StatList([new Stat(StatId.Life, life), new Stat(StatId.MaxLife, 100), new Stat(StatId.Level, 51), new Stat(StatId.Mana, 1000)]),
        };
        f.World.Monsters.AddRange(Enumerable.Range(0, 3).Select(i => Foe((uint)i + 1, new Point(103, 98 + i))));
        // The others 15 apart all round: nothing in reach is 13 clear of all of them.
        f.World.Monsters.AddRange(from x in Enumerable.Range(-5, 11) from y in Enumerable.Range(-5, 11) where (x, y) != (0, 0) select Foe((uint)(500 + 20 * x + y), new Point(100 + 15 * x, 100 + 15 * y)));
        f.World.Monsters.ForEach(m => f.Roles.Unhurt.Add(m.Id));
        f.Movement.Kind = MobilityKind.Blink;
        await new OutOfThePack(f.Monsters, f.Movement, f.Reporter, f.Clock, f.Lines).TryAsync(f.Context(f.World.Monsters[0]));
        Assert.Equal(hops, f.Movement.Blinks.Count);
        if (hops > 0)
            Assert.All(f.World.Monsters, m => Assert.True(f.Movement.Blinks[0].Item1.DistanceTo(m.Position) >= OutOfThePack.DeadlyClear));
    }

    /// <summary>
    /// The Chaos Sanctuary, run2739 06:37:38, replayed: Doom Knights and Venom Lords round them at 1 to 5, the forecast
    /// 1080 a second against their 814 life; at 90% the character rejuvenated, stayed, and was dead within the second. A crowd that takes
    /// half their life in the time a hop takes is hopped out of at once, their life full, no boss about; a crowd that does not, is
    /// not. Every class: the forecast is the game's tables against their own defence and resistances.
    /// </summary>
    [GoldenTheory]
    [InlineData(CharacterClass.Sorceress, 18, 1)]
    [InlineData(CharacterClass.Sorceress, 5, 0)]
    [InlineData(CharacterClass.Barbarian, 18, 0)]
    public async Task A_crowd_that_kills_them_within_a_hop_is_left_before_it_is_at_work(CharacterClass characterClass, int count, int hops)
    {
        var f = new Fixture(Golden.GoldenGame.Install!.Data);
        var character = characterClass == CharacterClass.Sorceress ? ThreatAssessmentTests.Sorceress65(AreaId.ChaosSanctuary) : ThreatAssessmentTests.Barbarian65(AreaId.ChaosSanctuary);
        f.Roles.Character = character with { Position = new Point(100, 100) };
        // The log's "Pack made of" at their death: kind, type, mods, where from them.
        const string Pack = "DoomKnight/Normal//-2,1 DoomKnight/Normal//-1,4 VenomLord/Minion/6+27+5/-3,3 VenomLord/SuperUnique/6+27+5+22/-2,6 DoomKnight/Normal//5,5 "
            + "VenomLord/Minion/6+27+5/-5,5 VenomLord/Minion/6+27+5/1,7 DoomKnight/Normal//-7,2 DoomKnight/Normal//-7,4 DoomKnight/Normal//-8,3 DoomKnight/Normal//-7,6 "
            + "DoomKnight/Normal//9,7 VenomLord/Minion/6+27+5/-4,11 DoomKnight/Normal//12,1 DoomKnight/Normal//-10,7 VenomLord/Minion/6+27+5/13,6 DoomKnight/Normal//12,8 DoomKnight/Normal//-1,17";
        var crowd = Pack.Split(' ').Take(count).Select((part, i) =>
        {
            var p = part.Split('/');
            var at = p[3].Split(',');
            return Foe((uint)i + 1, new Point(100 + int.Parse(at[0], CultureInfo.InvariantCulture), 100 + int.Parse(at[1], CultureInfo.InvariantCulture)), Enum.Parse<MonsterId>(p[0]), Enum.Parse<MonsterType>(p[1])) with
            {
                Mods = [.. p[2].Split('+', StringSplitOptions.RemoveEmptyEntries).Select(m => int.Parse(m, CultureInfo.InvariantCulture))],
                SuperUniqueId = p[1] == "SuperUnique" ? 36 : null, Mode = 1,
            };
        });
        f.World.Monsters.AddRange(crowd);
        f.Movement.Kind = MobilityKind.Blink;
        var tactic = new OutOfThePack(f.Monsters, f.Movement, f.Reporter, f.Clock, f.Lines) { Threats = ThreatAssessmentTests.Threat(Difficulty.Nightmare) };
        var said = ThreatAssessmentTests.Threat(Difficulty.Nightmare).Assess(f.Roles.Character, f.Roles.Character.Position, [.. f.World.Monsters.Where(m => m.Position.DistanceTo(f.Roles.Character.Position) <= OutOfThePack.Close)], ThreatStay.Fighting);
        // A hop out a moment before (the boss and their guards about), and the crowd round them again half a second later, as at 06:37:35:
        // the next only for a crowd that kills them within a hop.
        await tactic.TryAsync(f.Context(f.World.Monsters[0]));
        f.Movement.Blinks.Clear();
        f.Clock.Fake.Advance(TimeSpan.FromSeconds(0.5));
        var result = await tactic.TryAsync(f.Context(f.World.Monsters[0]));
        Assert.True(hops == f.Movement.Blinks.Count, $"{said.LifePerSecond:F0}/s {said.Reason}; {result}");
    }

    /// <summary>The Chaos Sanctuary, 12:24:46: one monster near them, eleven Doom Knights round their mercenary, and they were left to them.</summary>
    [GoldenTheory]
    [InlineData(40, 5, true)]
    [InlineData(80, 5, false)]
    [InlineData(40, 2, false)]
    [InlineData(70, 9, true)] // among nine Doom Knights, dead within two seconds
    [InlineData(70, 4, false)]
    public async Task Their_mercenary_dying_in_a_pack_is_teleported_out_with_them(int life, int pack, bool hops)
    {
        var f = new Fixture(Golden.GoldenGame.Install!.Data);
        f.World.Monsters.AddRange(Enumerable.Range(0, pack).Select(n => Foe((uint)n + 1, new Point(114, 98 + n), kind: MonsterId.DoomKnight)));
        f.World.Monsters.Add(new Monster { Id = new UnitId(90), Class = MonsterId.Guard, Position = new Point(112, 100), Stats = new StatList([new Stat(StatId.Life, Monster.FullLife * life / 100)]) });
        f.Movement.Kind = MobilityKind.Blink;
        var tactic = new MercenaryRescue(f.Reader, f.Monsters, f.Movement, f.Reporter, f.Clock, f.Lines);
        var context = f.Context(f.World.Monsters[0]);
        Assert.Equal(hops ? TacticVerdict.End : TacticVerdict.Pass, (await tactic.TryAsync(context)).Verdict);
        if (!hops)
            return;
        var move = Assert.Single(f.Movement.Blinks).Item1;
        Assert.All(f.World.Monsters.Where(m => !m.IsMercenary), m => Assert.True(move.DistanceTo(m.Position) >= OutOfThePack.Clear));
        Assert.Equal(TacticResult.Pass, await tactic.TryAsync(context));
        // Put down a dozen steps from the landing, as the game does, and the pack on them again: out once more, the sooner the more there are.
        f.Clock.Fake.Advance(TimeSpan.FromMinutes(1));
        f.Movement.Landed = to =>
        {
            f.World.Monsters.Clear();
            f.World.Monsters.AddRange(Enumerable.Range(0, pack).Select(n => Foe((uint)n + 20, new Point(to.X + 14, to.Y - 2 + n), kind: MonsterId.DoomKnight)));
            f.World.Monsters.Add(new Monster { Id = new UnitId(90), Class = MonsterId.Guard, Position = new Point(to.X + 12, to.Y), Stats = new StatList([new Stat(StatId.Life, Monster.FullLife * life / 100)]) });
        };
        f.Movement.Blinks.Clear();
        await tactic.TryAsync(context);
        f.Clock.Fake.Advance(TimeSpan.FromSeconds(16.0 / Math.Min(pack, 8) + 0.1));
        await tactic.TryAsync(context);
        Assert.Equal(2, f.Movement.Blinks.Count);
    }

    // One undead Stygian Doll near them is enough: it blows up as it dies. A living one is not.
    [GoldenTheory]
    [InlineData(MonsterId.UndeadStygianDoll, true)]
    [InlineData(MonsterId.StygianDoll, false)]
    public async Task One_that_blows_up_as_it_dies_is_hopped_clear_of(MonsterId kind, bool hops)
    {
        var f = new Fixture(Golden.GoldenGame.Install!.Data);
        var doll = Foe(1, new Point(105, 100), kind: kind);
        f.World.Monsters.Add(doll);
        f.Movement.Kind = MobilityKind.Blink;
        Assert.Equal(hops ? TacticVerdict.End : TacticVerdict.Pass, (await new OutOfThePack(f.Monsters, f.Movement, f.Reporter, f.Clock, f.Lines).TryAsync(f.Context(doll))).Verdict);
        Assert.Equal(hops ? 1 : 0, f.Movement.Blinks.Count);
    }

    // Others all about, so that nothing is 19 clear nor 13: the character gets away from the blast all the same.
    [GoldenFact]
    public async Task One_that_blows_up_is_hopped_away_from_though_no_landing_is_clear_of_all()
    {
        var f = new Fixture(Golden.GoldenGame.Install!.Data);
        var doll = Foe(1, new Point(105, 100), kind: MonsterId.UndeadStygianDoll);
        f.World.Monsters.Add(doll);
        for (var i = 0; i < 12; i++)
            f.World.Monsters.Add(Foe((uint)(i + 2), new Point(100 + (int)(26 * Math.Cos(i * Math.PI / 6)), 100 + (int)(26 * Math.Sin(i * Math.PI / 6)))));
        f.Movement.Kind = MobilityKind.Blink;
        Assert.Equal(TacticVerdict.End, (await new OutOfThePack(f.Monsters, f.Movement, f.Reporter, f.Clock, f.Lines).TryAsync(f.Context(doll))).Verdict);
        Assert.True(Assert.Single(f.Movement.Blinks).Item1.DistanceTo(doll.Position) > D2Dotnet.Data.MonsterStrength.BlastReach + 1);
    }

    [Fact]
    public void A_hop_out_lands_where_a_cast_reaches()
    {
        // (Hephasto: the farthest landing lay over the bottom panel, the cast went half as far, and they were on them again.)
        var f = new Fixture();
        var me = new Point(100, 100);
        Point[] enemies = [new(98, 98), new(97, 99), new(99, 97)];
        var grid = f.Context(Foe(1, enemies[0])).Grid;
        Assert.True(OutOfThePack.Landing(grid, me, enemies) is { } any && !Reaches(any));
        Assert.True(OutOfThePack.Landing(grid, me, enemies, Reaches) is { } reached && Reaches(reached));

        bool Reaches(Point p) => f.Casts.Reaches(me, p);
    }

    [Fact]
    public void A_hop_out_goes_back_the_way_the_character_came_before_the_ground_ahead()
    {
        // (The Chaos Sanctuary: the spot farthest from the pack the character saw was ahead, beside the next one.)
        var me = new Point(100, 100);
        Point[] enemies = [new(96, 100), new(97, 98), new(97, 103)];
        var grid = new Fixture().Context(Foe(1, enemies[0])).Grid;
        Assert.True(OutOfThePack.Landing(grid, me, enemies) is { } ahead && ahead.X > 105);
        var walked = new WalkedGround();
        walked.Note(AreaId.ChaosSanctuary, new Point(96, 130));
        walked.Note(AreaId.ChaosSanctuary, me);
        int? Since(Point p) => walked.Since(AreaId.ChaosSanctuary, p);
        Assert.True(OutOfThePack.Landing(grid, me, enemies, known: Since) is { Y: > 110 } back && Since(back) is not null);
        // What the character was driven onto since is known too, but not the way back.
        walked.Note(AreaId.ChaosSanctuary, new Point(124, 98));
        Assert.True(OutOfThePack.Landing(grid, me, enemies, known: Since) is { Y: > 110 });
        // None clear of them back there: the farthest, as before.
        Assert.Equal(OutOfThePack.Landing(grid, me, enemies), OutOfThePack.Landing(grid, me, enemies, known: _ => null));
    }

    [Fact]
    public void Where_the_character_has_been_is_the_line_between_their_steps_not_a_portal_s_jump_and_a_new_game_forgets_it()
    {
        var walked = new WalkedGround();
        walked.Note(AreaId.ChaosSanctuary, new Point(100, 100));
        walked.Note(AreaId.ChaosSanctuary, new Point(130, 100));
        Assert.True(walked.Knows(AreaId.ChaosSanctuary, new Point(115, 106)));
        Assert.False(walked.Knows(AreaId.ChaosSanctuary, new Point(115, 110)));
        Assert.False(walked.Knows(AreaId.RiverOfFlame, new Point(115, 100)));
        walked.Note(AreaId.ChaosSanctuary, new Point(300, 100));
        Assert.False(walked.Knows(AreaId.ChaosSanctuary, new Point(200, 100)));
        walked.Note(AreaId.PandemoniumFortress, new Point(310, 100));
        Assert.False(walked.Knows(AreaId.PandemoniumFortress, new Point(310, 100)));
        walked.ForgetGame();
        Assert.False(walked.Knows(AreaId.ChaosSanctuary, new Point(100, 100)));
    }

    [Fact]
    public void A_boss_with_three_guards_about_is_fought_after_them()
    {
        var boss = Foe(1, new Point(110, 100), type: MonsterType.Unique);
        var guards = new[] { Foe(2, new Point(108, 100)), Foe(3, new Point(105, 100)), Foe(4, new Point(112, 100)), Foe(5, new Point(160, 100)) };
        Assert.Equal(guards[..3], PlainBossTactic.GuardsToFight(new Point(100, 100), boss, [boss, .. guards], _ => false));
        Assert.Empty(PlainBossTactic.GuardsToFight(new Point(100, 100), boss, [boss, .. guards], m => m.Id == guards[0].Id));
        // (Still on their way to them: waited for, not gone back among.)
        Assert.Equal(3, PlainBossTactic.GuardsToFight(new Point(70, 100), boss, [boss, .. guards], _ => false, PlainBossTactic.Coming).Count);
        Assert.Empty(PlainBossTactic.GuardsToFight(new Point(70, 100), boss, [boss, .. guards], _ => false));
    }

    // ---- DiabloBeamDodge ----

    [Fact]
    public async Task Diablo_s_beam_is_dodged_off_their_line_when_their_life_falls_fast()
    {
        var f = new Fixture();
        var diablo = Foe(1, new Point(115, 100), kind: MonsterId.Diablo, type: MonsterType.SuperUnique);
        var tactic = new DiabloBeamDodge(f.Hazards, f.Vitals, f.Fight.Proof, f.Movement, f.Reporter, f.Clock, f.Lines);
        var context = f.Context(diablo);
        Assert.Equal(TacticResult.Pass, (await tactic.TryAsync(context))); // (their life steady)
        f.Vitals.Add(f.Now, 100);
        f.Roles.Character = f.Roles.Character with { Stats = new StatList([new Stat(StatId.Life, 90), new Stat(StatId.MaxLife, 100), new Stat(StatId.Level, 8)]) };
        context = f.Context(diablo);
        Assert.Equal(TacticResult.Handled, (await tactic.TryAsync(context)));
        var hop = Assert.Single(f.Movement.Blinks);
        Assert.True(HazardService.FromRay(diablo.Position, Here, hop.Point) >= 6);
        Assert.InRange(hop.Point.DistanceTo(diablo.Position), 14, 24);
        Assert.Equal(["out of Diablo's lightning"], f.Fight.Proofs);
        Assert.Contains("out of Diablo's lightning", f.Reporter.Told);
        // At most once a second.
        Assert.Equal(TacticResult.Pass, (await tactic.TryAsync(context)));
        f.Clock.Fake.Advance(TimeSpan.FromMilliseconds(1100));
        f.Vitals.Add(f.Now, 100);
        Assert.Equal(TacticResult.Handled, (await tactic.TryAsync(context)));
        Assert.Single(f.Fight.Proofs); // (pictured the first time only)
    }

    // (95 % to 29 % life before the first step aside: run4042 00:07:31, 25 December 2026.)
    [Fact]
    public async Task Diablo_s_beam_is_dodged_as_they_cast_it_once_a_cast_and_before_a_share_of_their_life_is_taken()
    {
        var f = new Fixture();
        Monster Diablo(uint mode) => Foe(1, new Point(107, 100), kind: MonsterId.Diablo, type: MonsterType.Unique) with { Mode = mode };
        var tactic = new DiabloBeamDodge(f.Hazards, f.Vitals, f.Fight.Proof, f.Movement, f.Reporter, f.Clock, f.Lines);
        Assert.True(tactic.Order < 545); // (ShareOfABossFirst)
        var stands = f.Context(Diablo(mode: 1));
        Assert.Equal(TacticResult.Pass, await tactic.TryAsync(stands));
        var context = new FightContext(stands.Session, f.Roles.Character, Diablo(mode: 7), f.Roles.GridHere) { Reach = stands.Reach };
        Assert.Equal(TacticResult.Handled, await tactic.TryAsync(context));
        Assert.True(HazardService.FromRay(new Point(107, 100), Here, Assert.Single(f.Movement.Blinks).Point) >= 6);
        Assert.Equal(TacticResult.Pass, await tactic.TryAsync(context)); // (the same cast)
        Assert.Equal(TacticResult.Pass, await tactic.TryAsync(stands));
        Assert.Equal(TacticResult.Handled, await tactic.TryAsync(context)); // (the next)
        Assert.Equal(2, f.Movement.Blinks.Count);
    }

    // (76 % to 36 % within two seconds from 3 away, the Oak Sage dead in it, and the character on the way to the portal: run4396 02:51:12, 29 December 2026.)
    [Fact]
    public async Task One_who_casts_from_close_by_goes_round_to_Diablo_s_flank_as_the_beam_begins()
    {
        var f = new Fixture();
        f.Movement.Blink = false;
        Monster Diablo(uint mode) => Foe(1, new Point(103, 100), kind: MonsterId.Diablo, type: MonsterType.Unique) with { Mode = mode };
        var tactic = new DiabloBeamDodge(f.Hazards, f.Vitals, f.Fight.Proof, f.Movement, f.Reporter, f.Clock, f.Lines);
        Assert.Equal(TacticResult.Pass, await tactic.TryAsync(f.Context(Diablo(mode: 10), reach: 4)));
        var context = f.Context(Diablo(mode: 7), reach: 4);
        Assert.Equal(TacticResult.Handled, await tactic.TryAsync(context));
        var to = Assert.Single(f.Movement.Escapes);
        Assert.True(HazardService.FromRay(context.Target.Position, Here, to) >= 3);
        Assert.InRange(to.DistanceTo(context.Target.Position), 2, 4);
        Assert.Equal(TacticResult.Pass, await tactic.TryAsync(context)); // (once a cast: from there the character casts on)
    }

    [Fact]
    public async Task Only_Diablo_s_beam_is_dodged_so()
    {
        var f = new Fixture();
        f.Vitals.Add(f.Now, 100);
        f.Roles.Character = f.Roles.Character with { Stats = new StatList([new Stat(StatId.Life, 80), new Stat(StatId.MaxLife, 100)]) };
        var tactic = new DiabloBeamDodge(f.Hazards, f.Vitals, f.Fight.Proof, f.Movement, f.Reporter, f.Clock, f.Lines);
        Assert.Equal(TacticResult.Pass, (await tactic.TryAsync(f.Context(Foe(1, new Point(115, 100), kind: MonsterId.Mephisto, type: MonsterType.SuperUnique)))));
    }

    // ---- AvoidRetaliation ----

    [Fact]
    public async Task A_lightning_thrower_close_is_stepped_off_to_ten_with_a_clear_shot()
    {
        var f = new Fixture();
        var beetle = Foe(1, new Point(105, 100), kind: MonsterId.DungSoldier);
        f.World.Monsters.Add(beetle);
        var tactic = new AvoidRetaliation(f.Monsters, f.Fight, f.Reporter, f.Lines);
        var context = f.Context(beetle);
        Assert.Equal(TacticResult.Handled, (await tactic.TryAsync(context)));
        var to = Assert.Single(f.Fight.Walks);
        Assert.True(to.DistanceTo(beetle.Position) >= 10);
        Assert.Equal(Here, context.Session.ShockFrom);
        Assert.Contains("keeping off the line of the Dung Soldier's lightning", f.Reporter.Told);
        // One whose skill does not reach from there stays: off it, nothing is cast.
        Assert.Equal(TacticResult.Pass, await new AvoidRetaliation(f.Monsters, f.Fight, f.Reporter, f.Lines).TryAsync(f.Context(beetle, reach: 7)));
        // The step got them nowhere (the character still stands where it started): the character fights from here, no more steps this fight.
        Assert.Equal(TacticResult.Pass, (await tactic.TryAsync(context)));
        Assert.Equal(3, context.Session.ShockSteps);
        Assert.Contains("DungSoldier throws lightning when hit, but the character cannot get off it (the last step got them nowhere): fighting from here.", f.Lines.Lines);
    }

    [Fact]
    public async Task The_step_off_a_lightning_thrower_stays_by_their_own_portal()
    {
        var f = new Fixture();
        var beetle = Foe(1, new Point(103, 103), kind: MonsterId.DungSoldier);
        f.World.Monsters.Add(beetle);
        var home = new Point(100, 112);
        var tactic = new AvoidRetaliation(f.Monsters, f.Fight, f.Reporter, f.Lines) { Portal = _ => home };
        Assert.Equal(TacticResult.Handled, await tactic.TryAsync(f.Context(beetle)));
        var to = Assert.Single(f.Fight.Walks);
        Assert.True(to.DistanceTo(home) <= ByOwnPortal.Near && to.DistanceTo(beetle.Position) >= 10);
    }

    [Fact]
    public async Task One_of_a_pack_of_lightning_throwers_is_not_stepped_off()
    {
        var f = new Fixture();
        var beetle = Foe(1, new Point(105, 100), kind: MonsterId.DungSoldier);
        f.World.Monsters.AddRange([beetle, Foe(2, new Point(107, 100), kind: MonsterId.DungSoldier), Foe(3, new Point(108, 102), kind: MonsterId.DungSoldier)]);
        // Three of them: the character still steps off. A fourth makes them a pack.
        Assert.Equal(TacticResult.Handled, await new AvoidRetaliation(f.Monsters, f.Fight, f.Reporter, f.Lines).TryAsync(f.Context(beetle)));
        f.World.Monsters.Add(Foe(4, new Point(110, 100), kind: MonsterId.DungSoldier));
        Assert.Equal(TacticResult.Pass, await new AvoidRetaliation(f.Monsters, f.Fight, f.Reporter, f.Lines).TryAsync(f.Context(beetle)));
        Assert.Single(f.Fight.Walks);
    }

    [Fact]
    public async Task Pinned_by_others_the_character_fights_a_lightning_thrower_from_where_the_character_stands()
    {
        var f = new Fixture();
        var enchanted = Foe(1, new Point(105, 100), type: MonsterType.Champion, mods: [(int)MonsterMod.LightningEnchanted]);
        f.World.Monsters.AddRange([enchanted, Foe(2, new Point(102, 100))]);
        var context = f.Context(enchanted);
        Assert.Equal(TacticResult.Pass, (await new AvoidRetaliation(f.Monsters, f.Fight, f.Reporter, f.Lines).TryAsync(context)));
        Assert.Empty(f.Fight.Walks);
        Assert.Contains(f.Lines.Lines, l => l.EndsWith("(pinned by others): fighting from here.", StringComparison.Ordinal));
        // One that does not throw lightning, or far off: not this rule.
        var plain = new Fixture();
        plain.World.Monsters.Add(Foe(1, new Point(105, 100)));
        Assert.Equal(TacticResult.Pass, (await new AvoidRetaliation(plain.Monsters, plain.Fight, plain.Reporter, plain.Lines).TryAsync(plain.Context(plain.World.Monsters[0]))));
    }

    // ---- Fixture ----

    private static Monster Foe(uint id, Point at, MonsterId kind = MonsterId.Zombie, MonsterType type = MonsterType.Normal, int life = 100,
        IReadOnlyList<int>? mods = null) =>
        new()
        {
            Id = new UnitId(id), Class = kind, Type = type, Position = at, Mods = mods ?? [],
            Stats = new StatList([new Stat(StatId.Life, life)]),
        };

    // An open level of 200 by 200 subtiles at the world's origin.
    private static MapGrid Open() =>
        new(new MapLevel { Id = AreaId.BloodMoor, Bounds = new Rect(0, 0, 40, 40), Collision = new CollisionMap(200, 200, new ushort[200 * 200]) });

    /// <summary>A tactic that notes it was asked and answers as told.</summary>
    private sealed class ByTarget(Func<FightContext, TacticResult> answer) : IFightTactic
    {
        public int Order => 100;

        public ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default) => ValueTask.FromResult(answer(context));
    }

    private sealed class Stub(string name, int order, List<string> asked, TacticResult answer) : IFightTactic
    {
        public string Name => name;

        public int Order => order;

        public Action<FightContext>? OnTry { get; init; }

        public ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default) => ValueTask.FromResult(Try(context));

        public TacticResult Try(FightContext context)
        {
            asked.Add(name);
            OnTry?.Invoke(context);
            return answer;
        }
    }

    private sealed class Fixture
    {
        public Fixture(GameDatabase? data = null, MapGrid? grid = null)
        {
            Roles = new Roles(grid ?? Open());
            World = new CombatWorld(() => Roles.Character);
            Data = data ?? new GameDatabase(new NoFiles());
            // (Stage 69, step 10: the casts' mana is the real SkillMana's, over the game's skills when given, else free.)
            Mana = AttackRoles.Mana(data);
            Reader = World.Reader(Data);
            Monsters = new MonsterQueries(Reader, Data, Roles, new Lazy<IHurtCheck>(() => Roles));
            Blacklist = new TargetBlacklist(Clock);
            Hazards = new HazardService(Reader, Roles.Heart, Roles, Movement, Reporter, Clock);
        }

        public FakeClock Clock { get; } = new();

        public DateTime Now => Clock.Time.GetUtcNow().UtcDateTime;

        public GameDatabase Data { get; }

        public SkillMana Mana { get; }

        public GameReader Reader { get; }

        public Roles Roles { get; }

        public FakeFight Fight { get; } = new();

        public CombatWorld World { get; }

        public MonsterQueries Monsters { get; }

        public TargetBlacklist Blacklist { get; }

        public HazardService Hazards { get; }

        public Moving Movement { get; } = new();

        public TeleportPlanner Casts => new(Roles.Heart, new Window(), Clock, new TeleportOptions());

        private sealed class Window : IClientArea
        {
            public (int X, int Y, int Width, int Height) ClientArea() => (0, 0, 1280, 720);
        }

        public TellingReporter Reporter { get; } = new();

        public VitalsHistory Vitals { get; } = new();

        public ListLogger<FightEngine> Lines { get; } = new();

        public ListLogger<CurseEvasion> CurseLines { get; } = new();

        public FightEngine Engine(IEnumerable<IFightTactic> tactics) =>
            new(Reader, Data, Monsters, Blacklist, Roles.Heart, Roles, Fight.Proof, Fight, new Lazy<IFieldUpkeep>(() => Fight),
                new Lazy<IMercenaryKindCheck>(() => Fight), new KeptAttack { Selected = SkillId.FireBolt }, Reporter, Clock, tactics, Lines);

        public CurseEvasion Curse() => new(Monsters, Hazards, Roles, Movement, Reporter, Clock, CurseLines);

        /// <summary>A first tick of a fight of <paramref name="target"/>.</summary>
        public FightContext Context(Monster target, int reach = RangedPositioning.CastRange) =>
            new(new FightSession(target.Id, target, target.Class.ToString(), Now, Now.AddSeconds(12)), Roles.Character, target, Roles.GridHere) { Reach = reach };
    }

    /// <summary>
    /// The moves asked of the movement, each made as <see cref="Kind"/>; a blink only (stage 41: the curse's, Diablo's
    /// beam's and the approach's teleports) kept in <see cref="Blinks"/>, and only when <see cref="Blink"/>.
    /// </summary>
    private sealed class Moving : IMovement
    {
        public List<Point> Escapes { get; } = [];

        public List<MoveRequest> Moves { get; } = [];

        public List<(Point Point, bool Quick, bool Fleeing)> Blinks { get; } = [];

        /// <summary>What else happens as a blink lands (the mercenary put down beside them).</summary>
        public Action<Point>? Landed { get; set; }

        /// <summary>What happens on the way of a move: a monster in it fought, no way found.</summary>
        public Func<Task>? OnTheWay { get; set; }

        public MobilityKind Kind { get; set; } = MobilityKind.Walk;

        /// <summary>A blink can be used (Teleport and the mana for it).</summary>
        public bool Blink { get; set; } = true;

        public IReadOnlyList<SkillId> RequiredSkills => Blink ? [SkillId.Teleport] : [];

        public bool Can(MobilityKind kind) => kind == MobilityKind.Walk || Blink;

        public bool Can(MobilityKind kind, MoveContext context) => Can(kind);

        public bool Has(MobilityKind kind) => Can(kind);

        public Task<bool> MoveToAsync(Point to, CancellationToken cancellationToken = default) => Task.FromResult(MoveTo(to));
        public Task<bool> EscapeAsync(Point to, CancellationToken cancellationToken = default) => Task.FromResult(Escape(to));
        public async Task<MobilityKind?> MoveAsync(MoveRequest request, CancellationToken cancellationToken = default)
        {
            var moved = Move(request);
            if (OnTheWay is { } onTheWay)
                await onTheWay();
            return moved;
        }

        public bool MoveTo(Point to) => true;

        public bool Escape(Point to)
        {
            Escapes.Add(to);
            return true;
        }

        public MobilityKind? Move(MoveRequest request)
        {
            if (request.Only == MobilityKind.Blink)
            {
                if (!Blink)
                    return null;
                Blinks.Add((request.To, request.Quick ?? request.Fleeing, request.Fleeing));
                Landed?.Invoke(request.To);
                return MobilityKind.Blink;
            }

            Moves.Add(request);
            if (Kind == MobilityKind.Walk)
                request.Trying?.Invoke(new Walking());
            return Kind;
        }

        // (Only its kind is asked: the walk's line and step are said before it.)
        private sealed class Walking : IMobility
        {
            public MobilityKind Kind => MobilityKind.Walk;

            public IReadOnlyList<SkillId> RequiredSkills => [];

            public bool CanCrossHiddenWalls => false;

            public bool CanUse(MoveContext context) => true;

            public bool Has(MainPlayer player) => true;

            public double Score(MoveContext context, Point to) => 0;

            public Task<bool> MoveToAsync(MoveContext context, Point to, CancellationToken cancellationToken = default) => Task.FromResult(MoveTo(context, to));

            public bool MoveTo(MoveContext context, Point to) => true;
        }
    }

    /// <summary>
    /// What the fight asks of the roles round it: the walk straight at a spot, the pictures (a key moment through a real
    /// ProofTrail, kept here), the survival check and the mercenary's kind at each tick (stage 69, step 10: was the
    /// ILegacyFight seam's fake; the casts' mana is the real SkillMana's, AttackRoles.Mana).
    /// </summary>
    private sealed class FakeFight : IStraightWalk, IFieldUpkeep, IMercenaryKindCheck, IScreenshots
    {
        public FakeFight()
        {
            var events = new AutomationEventBus();
            events.Subscribe<KeyMoment>(e => Proofs.Add(e.Moment));
            Proof = new ProofTrail(this, events, new AreaArrivalGuard(events));
        }

        /// <summary>The trail the fight's pictures go through (none running: each key moment kept in <see cref="Proofs"/>).</summary>
        public ProofTrail Proof { get; }

        public List<Point> Walks { get; } = [];

        public List<string> Proofs { get; } = [];

        public List<string> Screenshots { get; } = [];

        public int Drinks { get; private set; }

        public int MercenaryChecks { get; private set; }

        public Task<bool> MoveToAsync(Point point, CancellationToken cancellationToken) => Task.FromResult(MoveTo(point));

        public bool MoveTo(Point point)
        {
            Walks.Add(point);
            return true;
        }

        public Task DrinkIfNeededAsync(MainPlayer player, CancellationToken cancellationToken = default)
        {
            DrinkIfNeeded(player);
            return Task.CompletedTask;
        }

        public void DrinkIfNeeded(MainPlayer player) => Drinks++;

        public void CheckMercenaryKind() => MercenaryChecks++;

        public string Folder => "";

        public string? Screenshot(string reason)
        {
            Screenshots.Add(reason);
            return null;
        }

        // (A picture in the screenshots' own folder is one asked for on the flow: ScreenshotLater.)
        public string? Save(string folder, string prefix, string reason, bool log) => folder == Folder ? Screenshot(reason) : null;

        public void KeepWithinBudget()
        {
        }

        public void Flush()
        {
        }
    }

    /// <summary>
    /// What the combat asks of the roles round it: them (read through the library's heartbeat read), the grid, the act, the
    /// walk's state, the attack that cannot hurt, the boss fight's fight of one monster (stage 69, step 9: was the
    /// ILegacyCombat seam's fake).
    /// </summary>
    private sealed class Roles : IPlayerGrid, IWalkState, IActMap, IHurtCheck, IMonsterFight
    {
        private readonly MapGrid _grid;

        public Roles(MapGrid grid)
        {
            _grid = grid;
            Heart = FakeGame.Heart(() => Character);
        }

        /// <summary>Them, read afresh as the library reads them (each read is <see cref="Character"/> now).</summary>
        public HeartbeatPlayer Heart { get; }

        public MainPlayer Character { get; set; } = FakeGame.Alive(AreaId.BloodMoor) with
        {
            Position = Here, Class = CharacterClass.Sorceress,
            Stats = new StatList([new Stat(StatId.Life, 100), new Stat(StatId.MaxLife, 100), new Stat(StatId.Level, 8)]),
        };

        public HashSet<UnitId> Unhurt { get; } = [];

        // Unhurt only while it carries a modifier: one rolled for this game, which a new game may not roll again.
        public HashSet<UnitId> UnhurtByRoll { get; } = [];

        public bool Retreating => false;

        public bool Travelling => false;

        public (Point Target, IReadOnlyList<Point>? Path)? CurrentWalk => null;

        public GeneratedAct? KnownAct { get; set; } = new() { Levels = [new MapLevel { Id = AreaId.RogueEncampment }, new MapLevel { Id = AreaId.BloodMoor }] };

        public GeneratedAct Act => KnownAct!;

        public MapGrid GridHere() => _grid;

        public string StallFlags(Point from, Point to) => throw new NotSupportedException("No stall in the fight's tests.");

        public MapGrid? KnownGrid => _grid;

        public bool CanHurt(MainPlayer player, Monster monster) =>
            !Unhurt.Contains(monster.Id) && !(UnhurtByRoll.Contains(monster.Id) && monster.Mods.Count > 0);

        /// <summary>The boss fight's call of the fight of one monster (stage 36), else none.</summary>
        public Action<UnitId, int>? OnFight { get; set; }

        public Task FightAsync(UnitId id, int seconds, CancellationToken cancellationToken = default)
        {
            Fight(id, seconds);
            return Task.CompletedTask;
        }

        public void Fight(UnitId id, int seconds)
        {
            if (OnFight is null)
                throw new InvalidOperationException("The engine fights, not this fake.");
            OnFight(id, seconds);
        }
    }

    /// <summary>The monsters, corpses and missiles in sight, and them.</summary>
    private sealed class CombatWorld(Func<MainPlayer> player) : IGameReadSource
    {
        public List<Monster> Monsters { get; } = [];

        public List<Monster> Corpses { get; } = [];

        public List<Missile> Missiles { get; } = [];

        public List<GameObject> Objects { get; } = [];

        public Inventory Inventory { get; set; } = new();

        public GameReader Reader(GameDatabase data) =>
            new(new GameProcess(new NoMemory()), data, default(GameOffsets)) { Source = this };

        public T Read<T>(string read) => (T)(read switch
        {
            "Save" => null,
            "MainPlayer" => player(),
            "Monsters" => (object)Monsters.ToList(),
            "Corpses" => Corpses.ToList(),
            "Inventory" => Inventory,
            "Objects" => Objects.ToList(),
            // (Nearest first, as the game's read gives them.)
            "Missiles" => Missiles.OrderBy(m => m.Position.DistanceTo(player().Position)).ToList(),
            "IsInGame" or "PlayerInWorld" => true,
            _ => throw new InvalidOperationException($"A read of {read}, which this fake does not hold."),
        })!;
    }

    private sealed class NoFiles : IGameFileProvider
    {
        public bool Exists(string path) => false;

        // (monstats.txt with its columns and no row: no monster there is anything special.)
        public byte[]? ReadFile(string path) => path.EndsWith("/monstats.txt", StringComparison.Ordinal)
            ? System.Text.Encoding.ASCII.GetBytes(string.Join('\t', new[] { "Id", "NameStr", "AI", "spawn", "deathDmg", "killable" }
                .Concat(Enumerable.Range(1, 8).SelectMany(n => new[] { $"Skill{n}", $"aip{n}" })).Concat(Enumerable.Range(1, 3).Select(n => $"El{n}Type"))) + "\r\n")
            : null;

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
