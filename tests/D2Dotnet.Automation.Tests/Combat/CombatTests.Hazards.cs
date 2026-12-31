using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Automation.Town;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Combat;

// "It should try to move out of things like firewalls more" (14 December 2026): whose a fire is and whether it hurts, from
// the game's tables, for several classes; where the character steps, and that the character does not go back and forth.
public sealed partial class CombatTests
{
    private static Missile Named(string name, Point at) =>
        new() { Id = new UnitId(1), Name = name, Position = at, Element = "fire" };

    private static MainPlayer With(MainPlayer player, CharacterClass characterClass, params SkillId[] skills) =>
        player with { Class = characterClass, Skills = skills.ToDictionary(s => s, _ => new SkillPoints(20, 0, 0)) };

    [GoldenTheory]
    [InlineData("diabwall")] // Diablo's ring of fire
    [InlineData("vampirefirewall")] // the summoners', the Oblivion Knights' kin
    [InlineData("vampiremeteorfire")]
    [InlineData("vampiremeteorcenter")] // a Meteor still coming down
    [InlineData("countessfirewall")]
    [InlineData("monblizcenter")]
    [InlineData("corpsepoisoncloud")]
    [InlineData("primepoisoncloud")]
    [InlineData("catapult spike ball")] // the siege's catapults: about to burst into spikes, into bolts, into a cloud, into fire
    [InlineData("catapultchargedball")]
    [InlineData("catapult plague ball")]
    [InlineData("catapult meteor ball")]
    [InlineData("catapult cold ball")]
    public async Task Out_of_what_monsters_leave_on_the_ground_whatever_the_class(string missile)
    {
        foreach (var characterClass in new[] { CharacterClass.Sorceress, CharacterClass.Barbarian, CharacterClass.Paladin })
        {
            var f = new Fixture(GoldenGame.Install!.Data);
            f.Roles.Character = With(f.Player, characterClass, SkillId.Meteor);
            f.World.Missiles.Add(Named(missile, new Point(101, 100)));
            f.Reporter.Step = "walking on";
            string? told = null;
            f.Movement.OnEscape = () => told = f.Reporter.Step;
            Assert.True(await f.Hazards.StepOutOfFireAsync(f.Player));
            var to = Assert.Single(f.Movement.Escapes);
            Assert.True(to.DistanceTo(new Point(101, 100)) >= 5);
            Assert.StartsWith("stepping out of ", told, StringComparison.Ordinal);
            Assert.Equal("walking on", f.Reporter.Step);
        }
    }

    // (Before Baal's Council the Druid ran from hydra to hydra at 100 % life; run4091 13:06:14-13:06:44, 25 December 2026.)
    [Theory]
    [InlineData(22, 100, 100, false)]
    [InlineData(22, 100, 91, false)]
    [InlineData(22, 100, 90, true)]
    [InlineData(22, 60, 80, false)] // healed meanwhile
    [InlineData(0, 100, 100, true)] // fire on the ground: at once
    public void A_hydra_beside_the_character_is_left_once_it_has_taken_life(int sight, int before, int now, bool leaves)
    {
        var under = new Hazard("Hydra", new Point(101, 100), 5, new HazardWords("the hydra", "A hydra")) { Sight = sight };
        Assert.Equal(leaves, HazardService.WorthLeaving(under, before, now));
    }

    // (Twenty-five steps on foot, all of them in its fire, and the next one raised where they ended; run4457 20:50:02-20:50:14, 29 December 2026.)
    [Theory]
    [InlineData(22, HazardService.LongestWay, true)]
    [InlineData(22, HazardService.ShortWay, false)]
    [InlineData(8, HazardService.ShortWay, true)] // near the edge of its sight: a step or two on foot as well
    public void Out_of_the_sight_of_a_hydra_only_as_far_as_the_way_may_be(int sight, int longest, bool found)
    {
        var hydra = new Hazard("Hydra", new Point(101, 100), 5, new HazardWords("the hydra", "A hydra")) { Sight = sight };
        var to = HazardService.OutOfTheirSight(Open(), new Point(100, 100), [hydra.At], [], [hydra], longest);
        Assert.Equal(found, to is { } p && p.DistanceTo(hydra.At) > sight);
    }

    // (Nine Venom Lords before Baal breathed on the character for 31 s, 15 steps out of it at 78 % life; run4117 22:41:42-22:42:13, 25 December 2026.)
    [Theory]
    [InlineData(78, 78, false)]
    [InlineData(78, 69, false)]
    [InlineData(78, 68, true)]
    public void A_stream_breathed_at_the_character_is_left_once_it_has_taken_life(int before, int now, bool leaves)
    {
        var under = new Hazard("fetishinferno1", new Point(101, 100), 2, new HazardWords("the fire", "Fire")) { Sweeps = true };
        Assert.Equal(leaves, HazardService.WorthLeaving(under, before, now));
    }

    // (Run4572 06:11:54-06:11:56, 31 December 2026: a rejuvenation drunk in a Fetish Shaman's fire, and cast on in it.)
    [GoldenTheory]
    [InlineData(48, 90, 86, true)] // 8 and 4 of a hundred taken, whatever a potion gave between
    [InlineData(48, 90, 90, false)]
    [InlineData(56, 90, 86, false)]
    public async Task What_a_potion_gives_back_in_a_stream_was_taken_all_the_same(int hurt, int healed, int again, bool leaves)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.World.Missiles.Add(Named("fetishinferno1", Here));
        f.World.Monsters.Add(Foe(1, new Point(112, 100), kind: MonsterId.FetishShaman));
        MainPlayer At(int life) => f.Player with { Stats = new StatList([new Stat(StatId.Life, life), new Stat(StatId.MaxLife, 100)]) };
        foreach (var life in new[] { 56, hurt, healed })
            Assert.False(await f.Hazards.StepOutOfFireAsync(At(life)));
        Assert.Equal(leaves, await f.Hazards.StepOutOfFireAsync(At(again)));
    }

    [GoldenTheory]
    [InlineData(true, false, false)] // the hop dear: run
    [InlineData(false, false, true)]
    [InlineData(true, true, true)] // their life low: whatever the hop costs
    public async Task A_short_way_out_of_a_fire_is_run_while_a_hop_is_dear(bool dear, bool low, bool hops)
    {
        var f = new Fixture(GoldenGame.Install!.Data) { DearHop = dear };
        f.Roles.Character = With(f.Player, CharacterClass.Sorceress, SkillId.Teleport);
        if (low)
            f.Roles.Character = f.Roles.Character with { Stats = new StatList([.. f.Roles.Character.Stats.Where(s => s.Id != StatId.Life), new Stat(StatId.Life, 1)]) };
        f.World.Missiles.Add(Named("vampirefirewall", new Point(101, 100)));
        Assert.True(await f.Hazards.StepOutOfFireAsync(f.Roles.Character));
        Assert.Equal(hops ? 1 : 0, f.Movement.Escapes.Count);
        Assert.Equal(hops ? 0 : 1, f.Movement.Moves.Count(m => !m.Cast));
    }

    [GoldenTheory]
    [InlineData(CharacterClass.Sorceress, SkillId.Meteor, "meteorfire")]
    [InlineData(CharacterClass.Sorceress, SkillId.Meteor, "meteorcenter")]
    [InlineData(CharacterClass.Sorceress, SkillId.FireWall, "firewall")]
    [InlineData(CharacterClass.Sorceress, SkillId.Blizzard, "blizzardcenter")]
    [InlineData(CharacterClass.Druid, SkillId.MoltenBoulder, "moltenboulderfirepath")]
    [InlineData(CharacterClass.Amazon, SkillId.PlagueJavelin, "plaguejavcloud")]
    [InlineData(CharacterClass.Necromancer, SkillId.PoisonExplosion, "poisonexplosioncloud")]
    // Only the look of a Meteor's impact, whoever cast it, and of lightning where it strikes.
    [InlineData(CharacterClass.Sorceress, SkillId.Meteor, "firesmall")]
    [InlineData(CharacterClass.Paladin, SkillId.Zeal, "firesmall")]
    [InlineData(CharacterClass.Paladin, SkillId.Zeal, "lightninghit")]
    // A friend's, or cast by what the character wears: no monster near casts it.
    [InlineData(CharacterClass.Paladin, SkillId.Zeal, "meteorfire")]
    public async Task Their_own_fire_and_the_look_of_one_do_not_move_them(CharacterClass characterClass, SkillId skill, string missile)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.Roles.Character = With(f.Player, characterClass, skill);
        f.World.Missiles.Add(Named(missile, Here));
        Assert.False(await f.Hazards.StepOutOfFireAsync(f.Player));
        Assert.Empty(f.Movement.Escapes);
        Assert.Empty(f.Hazards.GroundFire());
    }

    [GoldenFact]
    public void An_inferno_is_the_demons_when_they_are_near_and_the_character_has_none_of_their_own()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        // (The one monster whose flames are the Sorceress's own missile; the Venom Lords of Act 4 have theirs, "megademoninferno".)
        var casters = GoldenGame.Install!.Data.MissileHazards.MonstersOf("infernoflame1");
        Assert.DoesNotContain(MonsterId.VenomLord, casters);
        f.World.Missiles.Add(Named("infernoflame1", Here));
        f.Roles.Character = With(f.Player, CharacterClass.Paladin, SkillId.Zeal);
        Assert.Empty(f.Hazards.GroundFire());
        f.World.Monsters.Add(Foe(1, new Point(112, 100), kind: casters.First()));
        Assert.NotEmpty(f.Hazards.GroundFire());
        f.Roles.Character = With(f.Player, CharacterClass.Sorceress, SkillId.Inferno);
        Assert.Empty(f.Hazards.GroundFire());
    }

    [GoldenTheory]
    [InlineData(CharacterClass.Necromancer, SkillId.RaiseSkeletalMage, "necromage4", 14)]
    [InlineData(CharacterClass.Assassin, SkillId.LightningSentry, "sentrylightninghit", 0)]
    [InlineData(CharacterClass.Sorceress, SkillId.Lightning, "lightningbolt", 30)]
    public async Task What_their_own_mages_and_traps_shoot_is_not_dodged_and_a_demon_s_bolt_is(CharacterClass characterClass, SkillId skill, string missile, int speed)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.Roles.Character = With(f.Player, characterClass, skill);
        f.World.Missiles.Add(Named(missile, new Point(102, 100)) with { Element = "ltng", Velocity = speed });
        Assert.False(await f.Hazards.DodgeLightningAsync(f.Roles.Character));
        Assert.Empty(f.Movement.Escapes);
        f.World.Missiles.Add(Named("lightunique", new Point(103, 100)) with { Element = "ltng", Velocity = 12 });
        Assert.True(await f.Hazards.DodgeLightningAsync(f.Roles.Character));
    }

    [GoldenFact]
    public void A_patch_that_is_nothing_to_them_is_left()
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.World.Missiles.Add(Named("corpsepoisoncloud", Here));
        f.Roles.Character = f.Player with { Stats = new StatList([new Stat(StatId.Life, 1500), new Stat(StatId.MaxLife, 1500), new Stat(StatId.Level, 80), new Stat(StatId.PoisonResist, 120)]) };
        Assert.Empty(f.Hazards.GroundFire());
    }

    [Fact]
    public void The_way_out_is_clear_of_every_patch_not_beside_a_monster_and_sees_what_the_character_fights()
    {
        IReadOnlyList<Point> fire = [new(100, 100), new(103, 100), new(100, 103), new(94, 100)];
        IReadOnlyList<Point> enemies = [new(112, 100), new(100, 112), new(100, 90)];
        var to = HazardService.WayOut(Walled(96, 97, 80, 120), Here, fire, enemies);
        Assert.NotNull(to);
        Assert.All(fire, p => Assert.True(to.Value.DistanceTo(p) >= 5));
        Assert.All(enemies, p => Assert.True(to.Value.DistanceTo(p) >= 7));
        Assert.True(to.Value.X > 96); // (in sight of them, not behind the wall)
    }

    // Stepped out along the stream, the next flame was on them (runs 3900-3922, 23 December 2026).
    [GoldenTheory]
    [InlineData(CharacterClass.Necromancer)]
    [InlineData(CharacterClass.Barbarian)]
    public async Task Out_of_a_stream_a_monster_breathes_the_step_is_off_its_line(CharacterClass characterClass)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.Roles.Character = With(f.Player, characterClass, SkillId.Zeal);
        f.World.Monsters.Add(Foe(1, new Point(90, 100), kind: MonsterId.VenomLord));
        f.World.Missiles.Add(Named("fetishinferno1", new Point(94, 100)));
        Assert.False(await f.Hazards.StepOutOfFireAsync(f.Player)); // (on its way, the first flame still 6 off: a cast meanwhile)
        f.World.Missiles.Add(Named("fetishinferno1", new Point(95, 100)));
        Assert.False(await f.Hazards.StepOutOfFireAsync(f.Player)); // (nothing lost to it yet)
        Hurt(f);
        Assert.True(await f.Hazards.StepOutOfFireAsync(f.Player));
        var to = Assert.Single(f.Movement.Escapes);
        Assert.True(Math.Abs(to.Y - 100) >= 4 || to.X >= 110, $"{to} is on the stream's line");
    }

    // (Out of a Venom Lord's fire twice, 1.2 s, four striking within 5 and no hammer thrown: run4141 03:23:52, 26 December 2026.)
    [GoldenTheory]
    [InlineData(CharacterClass.Paladin, 75, 90, false)]
    [InlineData(CharacterClass.Barbarian, 75, 90, false)]
    [InlineData(CharacterClass.Barbarian, 0, 90, true)] // unresisted
    [InlineData(CharacterClass.Barbarian, 75, 85, true)] // none there to fight
    [InlineData(CharacterClass.Sorceress, 75, 90, true)] // fights from afar
    public async Task One_who_fights_at_arms_length_stays_with_monsters_there_through_a_stream_they_resist(CharacterClass characterClass, int resist, int foeAt, bool leaves)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        var player = With(f.Player, characterClass, characterClass == CharacterClass.Sorceress ? SkillId.FireBall : SkillId.Zeal);
        f.Roles.Character = player with { Stats = new StatList([.. player.Stats.Where(s => s.Id != StatId.FireResist), new(StatId.FireResist, resist + 40)]) };
        f.World.Monsters.Add(Foe(1, new Point(foeAt, 100), kind: MonsterId.VenomLord));
        f.World.Missiles.Add(Named("fetishinferno1", new Point(95, 100)));
        f.World.Missiles.Add(Named("fetishinferno1", new Point(98, 100)));
        await f.Hazards.StepOutOfFireAsync(f.Player);
        Hurt(f);
        Assert.Equal(leaves, await f.Hazards.StepOutOfFireAsync(f.Player));
    }

    // (43 casts in 111 s of the Chaos Sanctuary's fights, the rest hopping out of streams that flew past: run4042 to run4044, 25 December 2026.)
    [GoldenTheory]
    [InlineData(CharacterClass.Sorceress)]
    [InlineData(CharacterClass.Barbarian)]
    public async Task A_stream_that_flies_past_them_is_not_stepped_out_of(CharacterClass characterClass)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.Roles.Character = With(f.Player, characterClass, SkillId.Zeal);
        f.World.Monsters.Add(Foe(1, new Point(95, 92), kind: MonsterId.VenomLord));
        f.World.Missiles.Add(Named("fetishinferno1", new Point(95, 100))); // (5 off, going south past them)
        Assert.False(await f.Hazards.StepOutOfFireAsync(f.Player));
        Hurt(f);
        Assert.False(await f.Hazards.StepOutOfFireAsync(f.Player)); // (hurt by something else)
        f.World.Missiles.Add(Named("fetishinferno1", new Point(98, 100))); // (its edge on them)
        Assert.False(await f.Hazards.StepOutOfFireAsync(f.Player));
        Hurt(f);
        Assert.True(await f.Hazards.StepOutOfFireAsync(f.Player));
    }

    // Twelve percent of their life gone.
    private static void Hurt(Fixture f)
    {
        var character = f.Roles.Character;
        var max = character.GetStat(StatId.MaxLife) ?? 0;
        var left = (character.LifePercent ?? 100) * max / 100 - (int)Math.Ceiling(0.12 * max);
        f.Roles.Character = character with { Stats = new StatList([.. character.Stats.Where(s => s.Id != StatId.Life), new Stat(StatId.Life, left)]) };
    }

    [Fact]
    public async Task Put_back_into_the_same_patch_twice_the_character_goes_on_through_it()
    {
        var f = new Fixture();
        f.World.Missiles.Add(Fire(1, new Point(101, 100), "flamefront"));
        Assert.True(await f.Hazards.StepOutOfFireAsync(f.Player)); // (the fake move leaves them where the character was)
        Assert.True(await f.Hazards.StepOutOfFireAsync(f.Player));
        Assert.False(await f.Hazards.StepOutOfFireAsync(f.Player));
        Assert.False(await f.Hazards.StepOutOfFireAsync(f.Player));
        f.Clock.Fake.Advance(TimeSpan.FromSeconds(6));
        Assert.True(await f.Hazards.StepOutOfFireAsync(f.Player));
    }

    // (Death Maulers' tentacles, a new patch at each strike: five seconds among them, 74 % to 43 %; run4598 15:21:25, 31 December 2026.)
    [Theory]
    [InlineData(105, 88, true)]
    [InlineData(105, 95, false)] // it takes little: on with the fight
    [InlineData(101, 88, false)] // the patch that lay there: what the character is after lies through it
    public async Task A_new_patch_that_hurts_is_stepped_out_of_all_the_same(int x, int life, bool leaves)
    {
        var f = new Fixture();
        f.World.Missiles.Add(Fire(1, new Point(101, 100), "flamefront"));
        Assert.True(await f.Hazards.StepOutOfFireAsync(f.Player));
        Assert.True(await f.Hazards.StepOutOfFireAsync(f.Player));
        Assert.False(await f.Hazards.StepOutOfFireAsync(f.Player));
        f.World.Missiles.Clear();
        f.World.Missiles.Add(Fire(2, new Point(x, 100), "flamefront"));
        f.Roles.Character = f.Player with { Position = new Point(x - 1, 100), Stats = new StatList([new Stat(StatId.Life, life), new Stat(StatId.MaxLife, 100)]) };
        Assert.Equal(leaves, await f.Hazards.StepOutOfFireAsync(f.Player));
    }

    [Fact]
    public async Task How_long_the_character_stood_in_it_and_the_life_it_took_are_logged()
    {
        var f = new Fixture();
        f.World.Missiles.Add(Fire(1, new Point(101, 100), "flamefront"));
        await f.Hazards.StepOutOfFireAsync(f.Player);
        f.Clock.Fake.Advance(TimeSpan.FromMilliseconds(160));
        f.Roles.Character = f.Player with { Position = new Point(110, 100), Stats = new StatList([new Stat(StatId.Life, 93), new Stat(StatId.MaxLife, 100)]) };
        Assert.False(await f.Hazards.StepOutOfFireAsync(f.Player));
        Assert.Contains("Out of the fire (flamefront) after 160 ms in it: life 100% to 93%.", f.HazardLines.Lines);
    }

    // (22 s of a new game's loading taken for time in a Pit Lord's fire: run4474 00:09:35, 30 December 2026.)
    [Fact]
    public async Task The_fire_of_a_game_left_is_forgotten_in_the_next()
    {
        var f = new Fixture();
        f.World.Missiles.Add(Fire(1, new Point(101, 100), "flamefront"));
        await f.Hazards.StepOutOfFireAsync(f.Player);
        f.Clock.Fake.Advance(TimeSpan.FromSeconds(22));
        f.World.Missiles.Clear();
        await f.Hazards.StepOutOfFireAsync(f.Player);
        Assert.DoesNotContain(f.HazardLines.Lines, l => l.Contains("ms in it", StringComparison.Ordinal));
    }

    [Fact]
    public void A_hop_lands_beside_the_fire_not_in_it()
    {
        var f = new Fixture();
        var to = new Point(120, 100);
        Assert.Equal(to, f.Hazards.ClearLanding(to));
        f.World.Missiles.Add(Fire(1, new Point(121, 100), "flamefront"));
        var clear = f.Hazards.ClearLanding(to);
        Assert.InRange(clear.DistanceTo(new Point(121, 100)), 5, 8); // (well clear of it, not one step on at its edge)
        Assert.Equal(to, f.Hazards.ClearLanding(to, _ => false)); // (nowhere else a cast reaches)
    }
}
