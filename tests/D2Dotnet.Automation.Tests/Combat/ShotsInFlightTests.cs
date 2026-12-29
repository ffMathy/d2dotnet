using System.Collections.Frozen;
using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Combat;

// "Against each target, there should only be exactly the amount of projectiles in the air needed to kill that target. Only once
// the projectile has hit or missed, the bot should re-fire" (2026-12-14): over the game's own tables, for a fire Sorceress, an
// Amazon's bow and a Necromancer's Bone Spear.
public sealed partial class FightEngineTests
{
    private sealed record Gun(Fixture F, SkillOnTarget On, SkillCooldowns Blasts, ShotsInFlight Shots);

    private static Gun Armed(CharacterClass who, SkillId skill, int points = 4)
    {
        var f = new Fixture(GoldenGame.Install!.Data);
        f.Roles.Character = f.Roles.Character with
        {
            Class = who,
            Stats = new StatList([new Stat(StatId.Life, 500), new Stat(StatId.MaxLife, 500), new Stat(StatId.Level, 65), new Stat(StatId.Mana, 500), new Stat(StatId.MaxMana, 500),
                new Stat(StatId.Dexterity, 200), new Stat(StatId.MinDamage, 40), new Stat(StatId.MaxDamage, 90)]),
            Skills = new Dictionary<SkillId, SkillPoints> { [skill] = new((ushort)points, 0, 0), [SkillId.Meteor] = new(20, 0, 0) }.ToFrozenDictionary(),
        };
        var on = new SkillOnTarget(f.Data, f.Monsters, () => Difficulty.Nightmare);
        var blasts = new SkillCooldowns(f.Clock.Time, () => f.Data.SkillTraits);
        return new Gun(f, on, blasts, new ShotsInFlight(on, blasts, f.Reader, f.Mana, f.Clock.Time, () => f.Data.SkillTraits, f.Lines));
    }

    // A monster with so much life that it takes this many casts of the skill.
    private static Monster Taking(Gun gun, SkillId skill, double casts, uint id, Point at)
    {
        var full = Left(Foe(id, at, MonsterId.Skeleton), 100);
        var percent = (int)Math.Round(100 * casts * gun.On.DamageTo(gun.F.Roles.Character, skill, full) / gun.On.LifeLeft(gun.F.Roles.Character, full)!.Value);
        Assert.InRange(percent, 1, 100);
        return Left(full, percent);
    }

    private static Missile Missile(Gun gun, SkillId skill, uint id, Point at) =>
        new() { Id = new UnitId(id), Class = 1, Name = gun.F.Data.SkillTraits.Find(skill)!.Missiles[0], Position = at, Velocity = 20 };

    private static void Pay(Gun gun, int mana) => gun.F.Roles.Character = gun.F.Roles.Character with
    {
        Stats = new StatList([.. gun.F.Roles.Character.Stats.Where(s => s.Id != StatId.Mana), new Stat(StatId.Mana, (gun.F.Roles.Character.GetStat(StatId.Mana) ?? 0) - mana)]),
    };

    [GoldenTheory]
    [InlineData(CharacterClass.Sorceress, SkillId.FireBall)]
    [InlineData(CharacterClass.Amazon, SkillId.FireArrow)]
    [InlineData(CharacterClass.Necromancer, SkillId.BoneSpear)]
    public void As_many_shots_as_it_takes_and_no_more_until_they_have_hit_or_missed(CharacterClass who, SkillId skill)
    {
        var gun = Armed(who, skill);
        var f = gun.F;
        var foe = Taking(gun, skill, 1.5, 1, new Point(125, 100));
        f.World.Monsters.Add(foe);
        gun.Shots.Aimed(f.Roles.Character, skill, foe, foe.Position, starts: true);
        gun.Shots.Look(f.Roles.Character);
        Assert.False(gun.Shots.Enough(f.Roles.Character, foe)); // none has left
        f.World.Missiles.Add(Missile(gun, skill, 1, new Point(103, 100)));
        gun.Shots.Look(f.Roles.Character);
        Assert.Equal(gun.On.DamageTo(f.Roles.Character, skill, foe), gun.Shots.Expected(f.Roles.Character, foe), 3);
        Assert.False(gun.Shots.Enough(f.Roles.Character, foe)); // it takes two
        // The same missile, flown on, is no second shot.
        f.Clock.Fake.Advance(TimeSpan.FromMilliseconds(300));
        f.World.Missiles[0] = Missile(gun, skill, 1, new Point(108, 100));
        gun.Shots.Look(f.Roles.Character);
        Assert.False(gun.Shots.Enough(f.Roles.Character, foe));
        f.World.Missiles.Add(Missile(gun, skill, 2, new Point(103, 100)));
        gun.Shots.Look(f.Roles.Character);
        Assert.True(gun.Shots.Enough(f.Roles.Character, foe));
        // Both gone and it stands there still: it is shot at again.
        f.World.Missiles.Clear();
        gun.Shots.Look(f.Roles.Character);
        f.Clock.Fake.Advance(TimeSpan.FromMilliseconds(100));
        gun.Shots.Look(f.Roles.Character);
        Assert.Equal(0, gun.Shots.Expected(f.Roles.Character, foe));
        Assert.False(gun.Shots.Enough(f.Roles.Character, foe));
    }

    [GoldenFact]
    public void A_shot_is_known_by_its_mana_too_and_one_cast_seen_both_ways_is_one_shot()
    {
        var gun = Armed(CharacterClass.Sorceress, SkillId.FireBall);
        var f = gun.F;
        var foe = Taking(gun, SkillId.FireBall, 1.5, 1, new Point(125, 100));
        f.World.Monsters.Add(foe);
        var one = gun.On.DamageTo(f.Roles.Character, SkillId.FireBall, foe);
        gun.Shots.Aimed(f.Roles.Character, SkillId.FireBall, foe, foe.Position, starts: true);
        Pay(gun, (int)Math.Ceiling(f.Mana.ManaCostOf(f.Roles.Character, SkillId.FireBall)));
        gun.Shots.Look(f.Roles.Character);
        Assert.Equal(one, gun.Shots.Expected(f.Roles.Character, foe), 3);
        f.Clock.Fake.Advance(TimeSpan.FromMilliseconds(80));
        f.World.Missiles.Add(Missile(gun, SkillId.FireBall, 1, new Point(103, 100)));
        gun.Shots.Look(f.Roles.Character);
        Assert.Equal(one, gun.Shots.Expected(f.Roles.Character, foe), 3);
        // Mana spent on getting somewhere else is no shot.
        Pay(gun, 60);
        f.Roles.Character = f.Roles.Character with { Position = new Point(80, 100) };
        f.Clock.Fake.Advance(TimeSpan.FromMilliseconds(280));
        gun.Shots.Look(f.Roles.Character);
        Assert.Equal(one, gun.Shots.Expected(f.Roles.Character, foe), 3);
        // Still flying long after it should have hit: it went past.
        f.Clock.Fake.Advance(TimeSpan.FromSeconds(3));
        gun.Shots.Look(f.Roles.Character);
        Assert.Equal(0, gun.Shots.Expected(f.Roles.Character, foe));
    }

    [GoldenFact]
    public void A_blast_coming_down_counts_for_who_stands_there_but_not_for_one_at_them()
    {
        var gun = Armed(CharacterClass.Sorceress, SkillId.FireBall);
        var f = gun.F;
        var there = Taking(gun, SkillId.FireBall, 0.5, 1, new Point(120, 100));
        var gone = there with { Id = new UnitId(2), Position = new Point(128, 100) };
        gun.Blasts.Cast(SkillId.Meteor, there.Position);
        Assert.True(gun.Shots.Enough(f.Roles.Character, there));
        Assert.False(gun.Shots.Enough(f.Roles.Character, gone));
        var close = there with { Id = new UnitId(3), Position = new Point(104, 100) };
        gun.Blasts.Cast(SkillId.Meteor, close.Position);
        Assert.False(gun.Shots.Enough(f.Roles.Character, close));
        f.Clock.Fake.Advance(TimeSpan.FromSeconds(2.5));
        Assert.False(gun.Shots.Enough(f.Roles.Character, there));
    }

    // A champion Bone Archer beside a wall lived through 112 to 200 % of its life from above seven times over (run4194, 26 December 2026).
    [GoldenFact]
    public void A_blast_that_did_nothing_to_one_that_stands_there_is_not_counted_on_again_until_it_moves()
    {
        var gun = Armed(CharacterClass.Sorceress, SkillId.FireBall);
        var f = gun.F;
        var foe = Taking(gun, SkillId.FireBall, 0.5, 1, new Point(120, 100));
        f.World.Monsters.Add(foe);
        gun.Blasts.Cast(SkillId.Meteor, foe.Position);
        Assert.True(gun.Shots.Enough(f.Roles.Character, foe));
        gun.Shots.LeaveToThem(f.Roles.Character, foe, forAnother: false);
        for (var i = 0; i < 8; i++)
        {
            f.Clock.Fake.Advance(TimeSpan.FromMilliseconds(500));
            gun.Shots.Look(f.Roles.Character);
        }

        gun.Blasts.Cast(SkillId.Meteor, foe.Position);
        Assert.Equal(0, gun.Shots.Expected(f.Roles.Character, foe));
        Assert.False(gun.Shots.Enough(f.Roles.Character, foe));
        Assert.True(gun.Shots.MissesThere(foe));
        Assert.False(gun.Shots.MissesThere(foe with { Position = new Point(125, 100) }));
        // Shot at instead: with the storm the build's best, the bolt is chosen for it, and the storm for another.
        var before = f.Roles.Character;
        var attack = TwoElements(f, build: Profiles.BlizzardSorceress, shots: gun.Shots);
        f.Roles.Character = With(f, (SkillId.Blizzard, 20), (SkillId.GlacialSpike, 20), (SkillId.IceBlast, 7), (SkillId.IceBolt, 1), (SkillId.ColdMastery, 3));
        var champion = foe with { Type = MonsterType.Champion };
        Assert.Equal(SkillId.GlacialSpike, attack.Choose(f.Roles.Character, champion));
        Assert.Equal(SkillId.Blizzard, attack.Choose(f.Roles.Character, champion with { Id = new UnitId(2) }));
        f.Roles.Character = before;
        // Another there, and this one elsewhere, are counted on as before.
        Assert.True(gun.Shots.Enough(f.Roles.Character, foe with { Id = new UnitId(2) }));
        var moved = foe with { Position = new Point(125, 100) };
        gun.Blasts.Cast(SkillId.Meteor, moved.Position);
        Assert.True(gun.Shots.Enough(f.Roles.Character, moved));
    }

    [GoldenFact]
    public void The_next_shot_is_chosen_as_if_the_blast_coming_down_missed()
    {
        var gun = Armed(CharacterClass.Sorceress, SkillId.FireBall);
        var f = gun.F;
        var foe = Taking(gun, SkillId.FireBall, 0.5, 1, new Point(120, 100));
        f.World.Monsters.Add(foe);
        gun.Blasts.Cast(SkillId.Meteor, foe.Position);
        Assert.True(gun.Shots.Expected(f.Roles.Character, foe) > 0);
        Assert.Equal(0, gun.Shots.ExpectedOfShots(f.Roles.Character, foe));
        // A shot at it counts for both.
        gun.Shots.Aimed(f.Roles.Character, SkillId.FireBall, foe, foe.Position, starts: true);
        f.World.Missiles.Add(Missile(gun, SkillId.FireBall, 1, new Point(103, 100)));
        gun.Shots.Look(f.Roles.Character);
        Assert.Equal(gun.On.DamageTo(f.Roles.Character, SkillId.FireBall, foe), gun.Shots.ExpectedOfShots(f.Roles.Character, foe), 3);
    }

    // 302% of a Mauler's life was on its way in a Meteor it walked out from under (2026-12-14), and 100 to 105% of a Council Member's did not do.
    [GoldenFact]
    public void A_blast_counts_for_who_will_be_under_it_and_what_would_just_do_is_not_enough()
    {
        var gun = Armed(CharacterClass.Sorceress, SkillId.FireBall);
        var f = gun.F;
        var motion = new MonsterMotionTracker(f.Clock.Time);
        var shots = new ShotsInFlight(gun.On, gun.Blasts, f.Reader, f.Mana, f.Clock.Time, () => f.Data.SkillTraits, f.Lines) { Motion = motion };
        var off = Taking(gun, SkillId.FireBall, 0.5, 1, new Point(117, 100));
        var stays = off with { Id = new UnitId(2), Position = new Point(120, 102) };
        motion.Read([off, stays]);
        f.Clock.Fake.Advance(TimeSpan.FromSeconds(0.5));
        off = off with { Position = new Point(120, 100) };
        motion.Read([off, stays]);
        gun.Blasts.Cast(SkillId.Meteor, off.Position);
        Assert.True(shots.Enough(f.Roles.Character, stays));
        Assert.False(shots.Enough(f.Roles.Character, off));
        var just = Taking(gun, SkillId.FireBall, 0.99, 3, new Point(130, 100));
        shots.Aimed(f.Roles.Character, SkillId.FireBall, just, just.Position, starts: true);
        f.World.Missiles.Add(Missile(gun, SkillId.FireBall, 1, new Point(103, 100)));
        shots.Look(f.Roles.Character);
        Assert.True(shots.Expected(f.Roles.Character, just) >= gun.On.LifeLeft(f.Roles.Character, just)!.Value * 0.95);
        Assert.False(shots.Enough(f.Roles.Character, just));
    }

    // (Two Oblivion Knights by turns, a tenth of either off each time: run4289 00:55:07, 28 December 2026.)
    [GoldenTheory]
    [InlineData(1.6, true)]
    [InlineData(0.4, false)]
    public async Task One_is_left_to_a_blast_for_the_others_only_when_it_takes_half_of_its_life_or_more(double ofIt, bool left)
    {
        var gun = Armed(CharacterClass.Sorceress, SkillId.FireBall);
        var f = gun.F;
        var at = new Point(115, 100);
        // (As strong as it has to be for the blast to take that much of it.)
        var one = Left(Foe(1, at, MonsterId.DoomKnight), 100);
        var takes = gun.On.DamageTo(f.Roles.Character, SkillId.Meteor, one) / gun.On.LifeLeft(f.Roles.Character, one)!.Value;
        one = Left(one, Math.Clamp((int)(100 * takes / ofIt), 1, 100));
        var other = Left(Foe(2, new Point(100, 116), MonsterId.Skeleton), 100);
        f.World.Monsters.AddRange([one, other]);
        gun.Blasts.Cast(SkillId.Meteor, at);
        var selector = new SummonersFirstSelector(f.Monsters) { Shots = gun.Shots, Blasts = gun.Blasts };
        Assert.Equal(left ? other : one, selector.Next(f.Roles.Character, Open(), [one, other]));
        Assert.Equal(left ? TacticResult.End("left for the others: a blast is on its way down on it") : TacticResult.Pass,
            await new SummonerPriority(f.Monsters, f.Blacklist) { Blasts = gun.Blasts, Selector = selector }.TryAsync(f.Context(one)));
    }

    [GoldenFact]
    public async Task With_enough_on_its_way_another_is_shot_at_and_with_none_about_the_character_waits_for_them()
    {
        var gun = Armed(CharacterClass.Sorceress, SkillId.FireBall);
        var f = gun.F;
        var rule = new EnoughOnItsWay(gun.Shots, f.Monsters, f.Blacklist, f.Clock);
        var foe = Taking(gun, SkillId.FireBall, 0.8, 1, new Point(120, 100));
        var other = Left(Foe(2, new Point(112, 110), MonsterId.Skeleton), 100);
        f.World.Monsters.AddRange([foe, other]);
        Assert.Equal(TacticResult.Pass, await rule.TryAsync(f.Context(foe)));
        gun.Shots.Aimed(f.Roles.Character, SkillId.FireBall, foe, foe.Position, starts: true);
        f.World.Missiles.Add(Missile(gun, SkillId.FireBall, 1, new Point(103, 100)));
        Assert.Equal(TacticVerdict.End, (await rule.TryAsync(f.Context(foe))).Verdict);
        Assert.Equal(other, new SummonersFirstSelector(f.Monsters) { Shots = gun.Shots }.Next(f.Roles.Character, Open(), [foe, other]));
        // Dead of it while the character shot at the other: told, as the fight with it was over.
        f.World.Missiles.Clear();
        f.World.Monsters.Remove(foe);
        gun.Shots.Look(f.Roles.Character);
        Assert.Contains(f.Lines.Lines, l => l.StartsWith("Skeleton 1: killed after ", StringComparison.Ordinal));
        // Alone, it is waited for.
        f.World.Monsters.Clear();
        var last = foe with { Id = new UnitId(5) };
        f.World.Monsters.Add(last);
        gun.Shots.Aimed(f.Roles.Character, SkillId.FireBall, last, last.Position, starts: true);
        f.World.Missiles.Add(Missile(gun, SkillId.FireBall, 9, new Point(103, 100)));
        Assert.Equal(TacticResult.Handled, await rule.TryAsync(f.Context(last)));
        // It lived: told too, and shot at again.
        f.World.Missiles.Clear();
        f.World.Monsters[0] = Left(last, 5);
        gun.Shots.Look(f.Roles.Character);
        f.Clock.Fake.Advance(TimeSpan.FromMilliseconds(100));
        Assert.Equal(TacticResult.Pass, await rule.TryAsync(f.Context(f.World.Monsters[0])));
        // (Told so only once its life has had the time to show what hit it: half of those told at once were dead a moment later.)
        Assert.DoesNotContain(f.Lines.Lines, l => l.Contains("lived through", StringComparison.Ordinal));
        f.Clock.Fake.Advance(TimeSpan.FromMilliseconds(400));
        gun.Shots.Look(f.Roles.Character);
        Assert.Contains(f.Lines.Lines, l => l.StartsWith("Skeleton 5 lived through what was to kill it", StringComparison.Ordinal)
            && l.Contains("FireBall: last seen 3 of 20 on its way, 17 from where it was aimed, 17 from its target, which is 0 from there", StringComparison.Ordinal));
    }

    [GoldenTheory]
    [InlineData(100, TacticVerdict.Pass)]
    [InlineData(20, TacticVerdict.Handled)]
    public async Task One_alone_is_waited_for_no_longer_than_a_cast_takes_while_there_is_mana_to_spare(int mana, TacticVerdict then)
    {
        var gun = Armed(CharacterClass.Sorceress, SkillId.FireBall);
        var f = gun.F;
        var rule = new EnoughOnItsWay(gun.Shots, f.Monsters, f.Blacklist, f.Clock);
        var foe = Taking(gun, SkillId.FireBall, 0.8, 1, new Point(120, 100));
        f.World.Monsters.Add(foe);
        gun.Shots.Aimed(f.Roles.Character, SkillId.FireBall, foe, foe.Position, starts: true);
        f.World.Missiles.Add(Missile(gun, SkillId.FireBall, 1, new Point(103, 100)));
        var tick = f.Context(foe);
        var player = tick.Player with { Stats = new StatList([.. tick.Player.Stats.Where(s => s.Id is not (StatId.Mana or StatId.MaxMana)), new Stat(StatId.Mana, mana), new Stat(StatId.MaxMana, 100)]) };
        FightContext Tick() => new(tick.Session, player, foe, () => tick.Grid);

        Assert.Equal(TacticResult.Handled, await rule.TryAsync(Tick()));
        f.Clock.Fake.Advance(TimeSpan.FromSeconds(player.CastingFrames / 25.0));
        Assert.Equal(then, (await rule.TryAsync(Tick())).Verdict);
    }

    // "Why some shots miss": a Slime Prince under the water, in the mode of one standing, took 16 of them in 30 s (2026-12-15).
    [GoldenTheory]
    [InlineData(CharacterClass.Sorceress, SkillId.FireBall, MonsterId.SlimePrince, 1)]
    [InlineData(CharacterClass.Amazon, SkillId.FireArrow, MonsterId.Skeleton, 2)]
    public async Task One_their_shots_go_through_is_left_until_it_moves(CharacterClass who, SkillId skill, MonsterId kind, int shots)
    {
        var gun = Armed(who, skill, 20);
        var f = gun.F;
        var foe = Left(Foe(1, new Point(112, 100), kind), 10) with { Mode = 1 };
        f.World.Monsters.Add(foe);
        var rule = new EnoughOnItsWay(gun.Shots, f.Monsters, new TargetBlacklist(f.Clock) { Hidden = gun.Shots.FliesThrough }, f.Clock);
        void Fly(uint id, int end)
        {
            f.Clock.Fake.Advance(TimeSpan.FromSeconds(1));
            gun.Shots.Aimed(f.Roles.Character, skill, foe, foe.Position, starts: true);
            f.World.Missiles.Add(Missile(gun, skill, id, new Point(103, 100)));
            gun.Shots.Look(f.Roles.Character);
            f.World.Missiles[0] = Missile(gun, skill, id, new Point(end, 100));
            gun.Shots.Look(f.Roles.Character);
            f.World.Missiles.Clear();
            f.Clock.Fake.Advance(TimeSpan.FromSeconds(3));
            gun.Shots.Look(f.Roles.Character);
        }

        // Gone at it: it has hit, whatever the life says.
        Fly(1, 111);
        Assert.False(gun.Shots.FliesThrough(foe.Id));
        for (var shot = 1; shot <= shots; shot++)
        {
            Assert.False(gun.Shots.FliesThrough(foe.Id));
            Fly((uint)(1 + shot), 121);
        }

        Assert.True(gun.Shots.FliesThrough(foe.Id));
        Assert.Equal(TacticVerdict.End, (await rule.TryAsync(f.Context(foe))).Verdict);
        Assert.Contains(f.Lines.Lines, l => l.Contains("cannot be hit where it is", StringComparison.Ordinal));
        // It comes out: fought again.
        f.World.Monsters[0] = foe with { Mode = 2 };
        Assert.False(gun.Shots.FliesThrough(foe.Id));
        Assert.Equal(TacticResult.Pass, await rule.TryAsync(f.Context(f.World.Monsters[0])));
    }

    // (Ten Bone Spears at a Devilkin 11 away, its life going from 25 % to 24 % by the golem's blows: run4117 22:31:48-22:31:55.)
    [GoldenTheory]
    [InlineData(CharacterClass.Necromancer, SkillId.BoneSpear)]
    [InlineData(CharacterClass.Amazon, SkillId.FireArrow)]
    public async Task Three_shots_that_end_before_one_standing_still_send_the_character_to_another_spot(CharacterClass who, SkillId skill)
    {
        var gun = Armed(who, skill, 20);
        var f = gun.F;
        var foe = Left(Foe(1, new Point(111, 100), MonsterId.Skeleton), 30) with { Mode = 1 };
        f.World.Monsters.Add(foe);
        uint id = 0;
        void Shoot()
        {
            gun.Shots.Aimed(f.Roles.Character, skill, f.World.Monsters[0], foe.Position, starts: true);
            f.World.Missiles.Add(Missile(gun, skill, ++id, new Point(103, 100)));
            gun.Shots.Look(f.Roles.Character);
            f.World.Missiles[0] = Missile(gun, skill, id, new Point(107, 100));
            gun.Shots.Look(f.Roles.Character);
            f.World.Missiles.Clear();
            gun.Shots.Look(f.Roles.Character);
            f.Clock.Fake.Advance(TimeSpan.FromMilliseconds(100));
            gun.Shots.Look(f.Roles.Character);
            f.Clock.Fake.Advance(TimeSpan.FromMilliseconds(500));
            gun.Shots.Look(f.Roles.Character);
        }

        Shoot();
        Shoot();
        Assert.False(gun.Shots.StoppedShort(f.Roles.Character, foe));
        // One that hurt it starts the count again.
        f.World.Monsters[0] = Left(foe, 10);
        gun.Shots.Aimed(f.Roles.Character, skill, foe, foe.Position, starts: true);
        Shoot();
        f.World.Monsters[0] = foe = Left(foe, 9);
        Shoot();
        Shoot();
        Shoot();
        var tactic = new NoDamageReposition(f.Monsters, f.Fight, f.Reporter, f.Clock) { ShotsStopped = gun.Shots.StoppedShort };
        var context = f.Context(foe);
        context.Session.LastLife = foe.LifePercent ?? 100;
        Assert.Equal(TacticResult.Handled, await tactic.TryAsync(context));
        Assert.Single(f.Fight.Walks);
        Assert.False(gun.Shots.StoppedShort(f.Roles.Character, foe));
    }

    [GoldenFact]
    public async Task Missiles_that_wander_past_one_standing_still_three_times_send_the_character_to_another_spot()
    {
        var gun = Armed(CharacterClass.Druid, SkillId.Tornado, 20);
        var f = gun.F;
        var foe = Left(Foe(1, new Point(106, 100), MonsterId.Skeleton), 30) with { Mode = 1 };
        f.World.Monsters.Add(foe);
        var at = f.Roles.Character.Position;
        gun.Shots.WentBy(at, foe, foe, 5);
        gun.Shots.WentBy(at, foe, foe, 5);
        Assert.False(gun.Shots.StoppedShort(f.Roles.Character, foe));
        // One that hurt it starts the count again; none seen, or one that came near, says nothing.
        gun.Shots.WentBy(at, foe, Left(foe, 20), 5);
        gun.Shots.WentBy(at, foe, foe, 5);
        gun.Shots.WentBy(at, foe, foe, null);
        gun.Shots.WentBy(at, foe, foe, 1);
        gun.Shots.WentBy(at, foe, foe, 5);
        Assert.False(gun.Shots.StoppedShort(f.Roles.Character, foe));
        gun.Shots.WentBy(at, foe, foe, 4);
        var tactic = new NoDamageReposition(f.Monsters, f.Fight, f.Reporter, f.Clock) { ShotsStopped = gun.Shots.StoppedShort };
        var context = f.Context(foe);
        context.Session.LastLife = foe.LifePercent ?? 100;
        Assert.Equal(TacticResult.Handled, await tactic.TryAsync(context));
        Assert.Single(f.Fight.Walks);
    }

    [GoldenFact]
    public void Of_two_bolts_the_cheaper_for_what_is_left_after_the_shot_on_its_way()
    {
        var (f, plain) = Economic(Difficulty.Nightmare, CharacterClass.Sorceress, 65, 100, 300, (SkillId.FireBolt, 20), (SkillId.FireBall, 20), (SkillId.FireMastery, 10));
        var foe = Left(Foe(1, new Point(112, 100), MonsterId.Skeleton), 100);
        f.World.Monsters.Add(foe);
        SkillId[] both = [SkillId.FireBall, SkillId.FireBolt];
        Assert.Equal(SkillId.FireBall, plain.Best(f.Roles.Character, SkillId.FireBolt, foe, both));
        var on = new SkillOnTarget(f.Data, f.Monsters, () => Difficulty.Nightmare);
        var economy = new SkillEconomy(on, f.Monsters, f.Mana) { OnItsWay = (character, m) => on.LifeLeft(character, m)!.Value * 0.99 };
        Assert.Equal(SkillId.FireBolt, economy.Best(f.Roles.Character, SkillId.FireBall, foe, both));
    }

    // "The one that's emitting frozen bolts must be of a separate type" (2026-12-14): frozenorb and frozenorbbolt are.
    [GoldenFact]
    public void A_Frozen_Orb_is_followed_by_its_centre_and_counts_what_its_bolts_still_do()
    {
        var gun = Armed(CharacterClass.Sorceress, SkillId.FrozenOrb);
        var f = gun.F;
        Assert.Equal(new MissileSpray(1, 10, 30, 18, 25, 16, 24, 25), f.Data.SkillTraits.Find(SkillId.FrozenOrb)!.Spray);
        var foe = Left(Foe(1, new Point(110, 100), MonsterId.Skeleton), 100);
        var beside = foe with { Id = new UnitId(2), Position = new Point(110, 104) };
        var far = foe with { Id = new UnitId(3), Position = new Point(150, 100) };
        f.World.Monsters.AddRange([foe, beside, far]);
        gun.Shots.Aimed(f.Roles.Character, SkillId.FrozenOrb, foe, foe.Position, starts: true);
        f.World.Missiles.Add(Missile(gun, SkillId.FrozenOrb, 1, new Point(101, 100)));
        gun.Shots.Look(f.Roles.Character);
        var bolt = gun.On.DamageOfAHit(f.Roles.Character, SkillId.FrozenOrb, foe);
        var whole = gun.Shots.Expected(f.Roles.Character, foe);
        Assert.Equal(gun.On.DamageTo(f.Roles.Character, SkillId.FrozenOrb, foe), whole, 3);
        Assert.InRange(whole / bolt, 4, 12);
        Assert.InRange(gun.Shots.Expected(f.Roles.Character, beside) / bolt, 2, 8);
        Assert.Equal(0, gun.Shots.Expected(f.Roles.Character, far));
        // Less and less is to come as it flies; its bolts beside it are no second Orb.
        f.Clock.Fake.Advance(TimeSpan.FromMilliseconds(800));
        f.World.Missiles[0] = Missile(gun, SkillId.FrozenOrb, 1, new Point(109, 100));
        f.World.Missiles.Add(new Missile { Id = new UnitId(2), Class = 2, Name = "frozenorbbolt", Position = new Point(103, 100), Velocity = 18 });
        gun.Shots.Look(f.Roles.Character);
        Assert.InRange(gun.Shots.Expected(f.Roles.Character, foe), bolt * 0.5, whole - 1);
        // Burst early on a wall: what it had not sent out never comes, and soon nothing does.
        f.World.Missiles.Clear();
        gun.Shots.Look(f.Roles.Character);
        Assert.True(gun.Shots.Expected(f.Roles.Character, foe) > 0);
        f.Clock.Fake.Advance(TimeSpan.FromSeconds(1.1));
        gun.Shots.Look(f.Roles.Character);
        Assert.Equal(0, gun.Shots.Expected(f.Roles.Character, foe));
    }
}
