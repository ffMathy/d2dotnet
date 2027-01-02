using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.Tests.Movement;
using D2Dotnet.Automation.Tests.Session;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Files;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;

namespace D2Dotnet.Automation.Tests.Navigation;

/// <summary>
/// Stage 30 of the architecture's migration: the SampleBot's WalkTo and WalkToCore moved into <see cref="Walker"/>, its state
/// into a <see cref="WalkSession"/> per call, and its chores at each step into the interjections, run by the
/// <see cref="InterjectionRunner"/> in the same order and never inside themselves (was the _usingObject flag).
/// </summary>
public sealed class WalkerTests
{
    // ---- WalkSession ----

    [Theory]
    [InlineData("Akara", "walking to Akara")]
    [InlineData("the way into the Tower Cellar", "walking to the way into the Tower Cellar")]
    [InlineData("on through BlackMarsh", "walking on through BlackMarsh")]
    public void The_walk_in_words_is_as_the_bot_said_it(string what, string words) =>
        Assert.Equal(words, new WalkSession(new Point(1, 2), what).Words);

    // ---- InterjectionRunner ----

    [Theory]
    [InlineData(true, 49, true)]
    [InlineData(true, 50, false)]
    [InlineData(false, 10, false)]
    [InlineData(true, null, false)]
    public void Gold_farming_keeps_half_of_their_mana_for_the_fights_and_walks_below_it(bool farming, int? mana, bool walks) =>
        Assert.Equal(walks, Walker.KeepsManaToFight(farming, mana));

    [Theory]
    [InlineData(false, 84, true)]
    [InlineData(true, 84, true)]
    [InlineData(false, 85, false)]
    [InlineData(false, null, false)]
    public void While_a_hop_is_dear_the_character_hops_from_a_nearly_full_orb_only(bool farming, int? mana, bool walks) =>
        Assert.Equal(walks, Walker.KeepsManaToFight(farming, mana, dear: true));

    [Theory]
    [InlineData(true, false, true, true)]
    [InlineData(true, true, true, false)] // on the way to the spot: hopped past
    [InlineData(true, false, false, false)]
    [InlineData(false, false, true, false)]
    public void At_a_farming_spot_what_is_in_reach_is_fought_before_the_next_hop(bool farming, bool travelling, bool inReach, bool fights) =>
        Assert.Equal(fights, Walker.FightsBeforeHopping(farming, travelling, inReach));

    [Fact]
    public async Task The_interjections_run_by_priority()
    {
        var log = new List<string>();
        var runner = new InterjectionRunner([new Errand("belt", 400, log), new Errand("oncoming", 100, log), new Errand("loot", 200, log),
            new Errand("shrines", 300, log)]);
        await runner.RunAsync(Context());
        Assert.Equal(["oncoming", "loot", "shrines", "belt"], log);
    }

    [Fact]
    public async Task The_character_runs_on_while_what_comes_after_the_fight_is_asked_after()
    {
        var log = new List<string>();
        var runner = new InterjectionRunner([new Errand("traps", 90, log), new Errand("oncoming", 100, log), new Errand("loot", 200, log), new Errand("belt", 400, log) { Wanted = false }]);
        var (walker, _, _, _, _) = Make();
        await runner.RunAsync(new InterjectionContext(walker.Walker, new WalkSession(new Point(150, 100), "Akara"), () => false) { RunOn = () => log.Add("on") });
        Assert.Equal(["traps", "oncoming", "on", "loot", "on"], log);
    }

    [Fact]
    public async Task One_not_wanted_is_skipped_and_the_rest_run()
    {
        var log = new List<string>();
        var runner = new InterjectionRunner([new Errand("loot", 200, log), new Errand("belt", 400, log) { Wanted = false }]);
        await runner.RunAsync(Context());
        Assert.Equal(["loot"], log);
    }

    [Fact]
    public async Task One_is_never_started_inside_itself_but_the_others_run_there()
    {
        // (The walk to a chest: the fight and the pick-up on the way ran inside the chest's errand, the chests again
        // did not; that was UseNearbyObjects's _usingObject.)
        var log = new List<string>();
        var chest = new Errand("chests", 300, log);
        var runner = new InterjectionRunner([new Errand("oncoming", 100, log), chest, new Errand("belt", 400, log)]);
        chest.Inside = async () =>
        {
            Assert.True(runner.IsRunning(chest));
            await runner.RunAsync(Context());
        };
        await runner.RunAsync(Context());
        Assert.Equal(["oncoming", "chests", "oncoming", "belt", "belt"], log);
        Assert.False(runner.IsRunning(chest));
    }

    [Fact]
    public async Task An_interjection_that_throws_is_not_left_running()
    {
        var log = new List<string>();
        var failing = new Errand("fight", 100, log) { Inside = () => throw new InvalidOperationException("an interrupt") };
        var runner = new InterjectionRunner([failing]);
        await Assert.ThrowsAsync<InvalidOperationException>(() => runner.RunAsync(Context()));
        Assert.False(runner.IsRunning(failing));
    }

    // ---- The default interjections ----

    [Fact]
    public async Task The_chores_on_foot_are_the_walks_in_its_order_with_its_lines()
    {
        var (walker, _, legacy, _, _) = Make();
        var reporter = new Reporter();
        var clock = new FakeClock();
        var steps = new List<string>();
        reporter.OnStep = steps.Add;
        var runner = Defaults(legacy, walker.Movement, reporter, clock);
        await runner.RunAsync(new InterjectionContext(walker.Walker, new WalkSession(new Point(150, 100), "Akara"), () => false));
        Assert.Equal(["fight 18 worth=False", "pick up", "chests and shrines", "refill belt"], legacy.Calls);
        Assert.Equal(["walking to Akara (picking up)", "walking to Akara (chests and shrines)", "walking to Akara (refilling the belt)"], steps);
    }

    // (Thornwyn reached level 24 in the Chaos Sanctuary and fought on with their points unspent; run3872, 20:54:49, 22 December 2026.)
    [Fact]
    public async Task A_new_levels_points_are_spent_once_in_the_field_when_no_monster_is_near()
    {
        var (walker, movement, _, clock, _) = Make();
        var spender = new Spender();
        var errand = new PointSpendInterjection(new Lazy<D2Dotnet.Automation.Build.IPointSpender>(spender), movement.Heart, movement.Queries(hurts: true), clock);
        var context = new InterjectionContext(walker.Walker, new WalkSession(new Point(150, 100), "Akara"), () => false);
        Assert.False(errand.Wants(context)); // (no points)
        movement.SkillPoints = 1;
        Assert.True(errand.Wants(context));
        movement.Enemy = true;
        Assert.False(errand.Wants(context));
        movement.Enemy = false;
        movement.Area = AreaId.RogueEncampment;
        Assert.False(errand.Wants(context)); // (the town visit's)
        movement.Area = AreaId.BloodMoor;
        await errand.RunAsync(context);
        Assert.Equal(1, spender.Times);
        Assert.False(errand.Wants(context)); // (what is left over waits for the next level)
        // (A quest's point come since does not: Akara's for the Den of Evil, after the visit had spent the others; run4155, 26 December 2026.)
        movement.SkillPoints = 2;
        Assert.True(errand.Wants(context));
    }

    // (Aldren's mercenary lay dead for two minutes with 117,000 gold carried: run3973 01:37:39, 24 December 2026.)
    [Fact]
    public async Task A_mercenary_who_died_is_fetched_once_no_monster_is_near()
    {
        var (walker, movement, _, _, _) = Make();
        var (worth, trips) = (false, 0);
        var errand = new TownErrandInterjection(() => worth, _ => Task.FromResult(++trips > 0), movement.Heart, movement.Queries(hurts: true), new FakeNavigation());
        var context = new InterjectionContext(walker.Walker, new WalkSession(new Point(150, 100), "Akara"), () => false);
        Assert.False(errand.Wants(context));
        worth = true;
        Assert.True(errand.Wants(context));
        movement.Enemy = true;
        Assert.False(errand.Wants(context));
        // (Needed badly, one some way off is no reason to go on without.)
        movement.EnemyAway = 5;
        Assert.True(new TownErrandInterjection(() => true, _ => Task.FromResult(true), movement.Heart, movement.Queries(hurts: true), new FakeNavigation()) { QuietNow = () => 1 }.Wants(context));
        movement.Enemy = false;
        movement.Area = AreaId.RogueEncampment;
        Assert.False(errand.Wants(context));
        await errand.RunAsync(context);
        Assert.Equal(1, trips);
    }

    // (On at 76 % and 63 % of their life into the next pack, the belt nearly full: run4452 19:14:52 and 19:17:01, 29 December 2026.)
    [Theory]
    [InlineData(76, false, 1)]
    [InlineData(76, true, 0)] // one works already
    [InlineData(85, false, 0)] // it would be wasted
    [InlineData(85, false, 1, true)] // not on a run past them: run4677 13:01:33-13:01:43, 2 January 2027
    [InlineData(85, true, 0, true)]
    [InlineData(95, false, 0, true)]
    public async Task Hurt_and_walking_on_the_character_drinks_one_without_standing_for_it(int life, bool working, int drunk, bool onARun = false)
    {
        var (walker, movement, _, _, _) = Make();
        var clock = new FakeClock();
        var waits = 0;
        clock.OnWait = () => waits++;
        (movement.Life, movement.States) = (life, working ? [StateId.HealthPotion] : []);
        var (last, potions) = (DateTime.MinValue, 0);
        bool Drink(MainPlayer _)
        {
            (last, potions) = (clock.Fake.GetUtcNow().UtcDateTime, potions + 1);
            return true;
        }

        var along = new DrinkAlongInterjection(() => last, Drink, movement.Heart, new FakeNavigation(), clock) { Under = onARun ? DrinkAlongInterjection.BelowOnARun : DrinkAlongInterjection.Below };
        var context = new InterjectionContext(walker.Walker, new WalkSession(new Point(150, 100), "Akara"), () => false);
        // (The second look comes before the game shows the first potion at work.)
        for (var look = 0; look < 2; look++)
        {
            if (onARun)
                Assert.Equal(look == 0 && drunk > 0, along.DrinkIfDue());
            else if (along.Wants(context))
                await along.RunAsync(context);
        }

        Assert.Equal((drunk, 0), (potions, waits));
    }

    // (Three undead Stygian Dolls blew up beside the character, 23 % left, and they walked on into the next two: run4135 02:09:04, 26 December 2026.)
    [Fact]
    public async Task Hurt_by_a_blast_the_character_heals_up_before_going_on_unless_a_monster_comes()
    {
        var (walker, movement, _, _, _) = Make();
        var clock = new FakeClock();
        movement.Life = 40;
        var (blast, potions, working) = (DateTime.MinValue, 3, 0);
        bool Drink(MainPlayer _)
        {
            if (potions == 0)
                return false;
            potions--;
            working += 30;
            return true;
        }

        clock.OnWait = () =>
        {
            if (working > 0)
                (movement.Life, working) = (movement.Life + 1, working - 1);
        };
        var rest = new BlastRestInterjection(() => blast, Drink, movement.Heart, movement.Queries(hurts: true), new FakeNavigation(), clock);
        var context = new InterjectionContext(walker.Walker, new WalkSession(new Point(150, 100), "Akara"), () => false);
        Assert.False(rest.Wants(context));
        blast = clock.Fake.GetUtcNow().UtcDateTime;
        movement.Enemy = true;
        Assert.False(rest.Wants(context));
        movement.Enemy = false;
        Assert.True(rest.Wants(context));
        await rest.RunAsync(context);
        Assert.Equal((BlastRestInterjection.LifeToGoOn, 1), (movement.Life, potions));
        Assert.False(rest.Wants(context));

        // With nothing left to drink the character goes on, and does not try again for the same blast.
        (movement.Life, potions, working) = (40, 0, 0);
        Assert.True(rest.Wants(context));
        await rest.RunAsync(context);
        Assert.False(rest.Wants(context));

        // A blast long past is no reason.
        (movement.Life, potions, blast) = (40, 3, clock.Fake.GetUtcNow().UtcDateTime);
        clock.Fake.Advance(TimeSpan.FromMinutes(2));
        Assert.False(rest.Wants(context));
    }

    [Theory]
    [InlineData(78, true, true)]
    [InlineData(95, true, false)]
    [InlineData(78, false, false)]
    public async Task Before_bodies_that_may_be_blown_up_the_character_heals_up_without_a_blast_before(int life, bool bodies, bool rests)
    {
        var (walker, movement, _, _, _) = Make();
        var clock = new FakeClock();
        movement.Life = life;
        clock.OnWait = () => movement.Life++;
        var drunk = 0;
        var rest = new BlastRestInterjection(() => DateTime.MinValue, _ => ++drunk > 0, movement.Heart, movement.Queries(hurts: true), new FakeNavigation(), clock) { BodiesAbout = _ => bodies };
        var context = new InterjectionContext(walker.Walker, new WalkSession(new Point(150, 100), "Nihlathak"), () => false);
        Assert.Equal(rests, rest.Wants(context));
        if (!rests)
            return;
        await rest.RunAsync(context);
        Assert.Equal((BlastRestInterjection.LifeToGoOn, 1), (movement.Life, drunk));
        Assert.False(rest.Wants(context));
    }

    private sealed class Spender : D2Dotnet.Automation.Build.IPointSpender
    {
        public int Times { get; private set; }

        public Task SpendPointsAsync(CancellationToken cancellationToken = default)
        {
            Times++;
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task Travelling_by_teleport_the_shrines_alone_and_no_belt_asked_once()
    {
        var (walker, _, legacy, _, _) = Make();
        var reporter = new Reporter();
        var steps = new List<string>();
        reporter.OnStep = steps.Add;
        var runner = Defaults(legacy, walker.Movement, reporter, new FakeClock());
        var asked = 0;
        await runner.RunAsync(new InterjectionContext(walker.Walker, new WalkSession(new Point(150, 100), "Akara"), () => ++asked > 0));
        Assert.Equal(1, asked);
        Assert.Equal(["fight 18 worth=False", "pick up", "shrines only"], legacy.Calls);
        Assert.Equal("walking to Akara (shrines)", steps[^1]);
    }

    [Fact]
    public void Where_the_trip_ends_a_pack_counts_from_further_off()
    {
        // (The last two landings before the Chaos Sanctuary's entrance, and one on the way.)
        var target = new Point(7803, 5594);
        Assert.True(Walker.TripEnds(new Point(7803, 5613), target, 18));
        Assert.True(Walker.TripEnds(target, target, 18));
        Assert.False(Walker.TripEnds(new Point(7800, 5640), target, 18));
        Assert.True(Walker.PackWithin(tripEnds: true) > 12); // (the way round a pack keeps 12 from it)
        Assert.Equal(8, Walker.PackWithin(tripEnds: false));
    }

    [Theory]
    [InlineData(100)] // a hop is a quarter of it
    [InlineData(60)]
    public void A_hunt_keeps_three_shots_beside_the_hop_while_a_hop_is_dear(int manaPercent)
    {
        Assert.False(manaPercent < Walker.HuntingManaKept(dear: true));
        Assert.True(manaPercent - 25 >= 3 * 10); // (a Fire Ball a tenth of a small orb)
        Assert.True(Walker.HuntingManaKept(dear: false) < Walker.HuntingManaKept(dear: true));
    }

    [Theory]
    [InlineData(true, false, 5184, true)]
    [InlineData(true, false, 5194, true)] // the hop that landed them in a dozen
    [InlineData(true, false, 5215, false)] // farther off: a hop still
    [InlineData(true, true, 5184, false)] // gold farming
    [InlineData(false, false, 5184, false)] // the mana to spare
    public void The_last_stretch_is_run_while_a_hop_is_dear(bool dear, bool farming, int y, bool runs) =>
        Assert.Equal(runs, Walker.EndsOnFoot(dear, farming, new Point(7789, y), new Point(7815, 5155), 18));

    [Fact]
    public void A_hop_that_leaves_their_farther_on_foot_is_the_start_of_a_crossing_until_the_character_is_over()
    {
        var session = new WalkSession(new Point(150, 100), "Akara");
        session.OnFoot(124);
        Assert.False(session.Crossing);
        session.Hopped(124);
        session.OnFoot(157); // (over the lava's first half: the way on foot is back round)
        Assert.True(session.Crossing);
        session.Hopped(157);
        session.OnFoot(20);
        Assert.False(session.Crossing);
        // A hop along the way is none.
        session.Hopped(20);
        session.OnFoot(4);
        Assert.False(session.Crossing);
    }

    [Fact]
    public async Task Oncoming_monsters_are_fought_first_from_further()
    {
        var (walker, _, legacy, _, _) = Make();
        // (Stage 69, step 11: the threats are the library's ThreatTracker over the world's monsters: a Zombie beside them, on
        // their way, ahead and within 12; it was the seam's fake's list.)
        walker.Movement.Enemy = true;
        var log = new ListLogger<OncomingThreatInterjection>();
        var oncoming = Oncoming(legacy, walker.Movement, new FakeClock(), log);
        await oncoming.RunAsync(new InterjectionContext(walker.Walker, new WalkSession(new Point(150, 100), "Akara"), () => false));
        Assert.Equal(["fight 25 worth=True", "fight 18 worth=False"], legacy.Calls);
        Assert.Equal(["1 coming at them along the way ahead: fighting them first."], log.Lines);
    }

    [Fact]
    public async Task Travelling_only_what_is_worth_it_is_fought_unless_hemmed_in()
    {
        var (walker, _, legacy, _, _) = Make();
        legacy.Travelling = true;
        var oncoming = Oncoming(legacy, walker.Movement, new FakeClock());
        var session = new WalkSession(new Point(150, 100), "Akara");
        await oncoming.RunAsync(new InterjectionContext(walker.Walker, session, () => false));
        Assert.Equal(["fight 18 worth=True"], legacy.Calls);

        // (A step that failed: hemmed in, everything close, 8 at most while life is high.)
        legacy.Calls.Clear();
        session.Failures = 1;
        await oncoming.RunAsync(new InterjectionContext(walker.Walker, session, () => false));
        Assert.Equal(["fight 8 worth=True"], legacy.Calls);
    }

    [Theory]
    [InlineData(ThreatGrade.Nuisance, false)]
    [InlineData(ThreatGrade.Danger, true)]
    public async Task On_a_trip_what_is_no_danger_is_walked_past_and_what_is_one_is_fought(ThreatGrade grade, bool fought)
    {
        var (walker, _, legacy, _, _) = Make();
        legacy.Travelling = true;
        walker.Movement.Enemy = true;
        var worth = new List<bool>();
        legacy.OnFight = w => worth.Add(w(new Monster { Class = MonsterId.Zombie }));
        var engagement = new Engagement(new Combat.EngagementTests.Says(() => grade), walker.Movement.Queries(hurts: true), new D2Dotnet.Automation.Survival.FieldMode(), legacy);
        var oncoming = Oncoming(legacy, walker.Movement, new FakeClock(), engagement: engagement);
        // (A hit on the way is no reason to stop by itself.)
        walker.Walker.NoteHitWhileWalking();
        await oncoming.RunAsync(new InterjectionContext(walker.Walker, new WalkSession(new Point(150, 100), "Akara"), () => false));
        Assert.Equal(fought, worth.Contains(true));
    }

    [Fact]
    public async Task A_hit_on_the_way_is_fought_back_once_and_said()
    {
        var (walker, _, legacy, _, _) = Make();
        legacy.Travelling = true;
        var log = new ListLogger<OncomingThreatInterjection>();
        var oncoming = Oncoming(legacy, walker.Movement, new FakeClock(), log);
        walker.Walker.NoteHitWhileWalking();
        await oncoming.RunAsync(new InterjectionContext(walker.Walker, new WalkSession(new Point(150, 100), "Akara"), () => false));
        Assert.Equal(["Hit while walking (life 100%): fighting back."], log.Lines);
        Assert.Equal(["fight 8 worth=True"], legacy.Calls);
        Assert.False(walker.Walker.HitWhileWalking);
    }

    [Fact]
    public async Task What_took_long_on_the_way_is_told_without_the_fights_and_trips_inside_it()
    {
        // (Run 2665: "picking up on the way took 39000 ms" was a trip to town to sell.)
        var (walker, _, legacy, clock, _) = Make();
        var log = new ListLogger<LootInterjection>();
        legacy.OnPickUp = async () =>
        {
            clock.Fake.Advance(TimeSpan.FromMilliseconds(300));
            using (new SpentTime(clock.Time, "a trip to town to sell"))
            {
                await Task.Yield();
                using (new SpentTime(clock.Time, "fighting"))
                    clock.Fake.Advance(TimeSpan.FromSeconds(30));
            }
        };
        var loot = new LootInterjection(new Lazy<D2Dotnet.Automation.Interaction.INearbyLoot>(legacy), new Reporter(), clock, log);
        await loot.RunAsync(new InterjectionContext(walker.Walker, new WalkSession(new Point(150, 100), "Akara"), () => false));
        Assert.Equal(["Slow: picking up on the way took 300 ms (and 30000 ms of a trip to town to sell)."], log.Lines);

        // Nothing of its own: no line.
        log.Lines.Clear();
        legacy.OnPickUp = () =>
        {
            using (new SpentTime(clock.Time, "fighting"))
                clock.Fake.Advance(TimeSpan.FromSeconds(5));
            return Task.CompletedTask;
        };
        await loot.RunAsync(new InterjectionContext(walker.Walker, new WalkSession(new Point(150, 100), "Akara"), () => false));
        Assert.Empty(log.Lines);
    }

    // ---- Walker ----

    [Fact]
    public async Task Round_a_poison_cloud_on_the_way_and_says_so()
    {
        MoveWorld? world = null;
        Point target = default;
        var moving = new List<string>();
        var log = new ListLogger<Walker>();
        var (fixture, movement, _, _, _) = Make(character => GroundCosts.Of([new DearPatch("the poison cloud", new Point(target.X - 20, target.Y), 4, 12)]), log, s =>
        {
            if (!s.Contains("(moving to", StringComparison.Ordinal))
                return;
            moving.Add(s);
            world!.At = target;
        });
        (world, target) = (movement, new Point(movement.At.X + 40, movement.At.Y));
        await fixture.Walker.WalkToAsync(Open(), target, arriveWithin: 2, fight: false);
        Assert.StartsWith("walking to Akara, round the poison cloud (moving to", Assert.Single(moving), StringComparison.Ordinal);
        Assert.Single(log.Lines, l => l.StartsWith("Round the poison cloud: ", StringComparison.Ordinal) && l.Contains("steps more; through it would take some", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_walk_where_the_character_is_names_the_spot_and_ends_with_no_session()
    {
        var (fixture, movement, legacy, _, steps) = Make();
        await fixture.Walker.WalkToAsync(Open(), movement.At, arriveWithin: 2, fight: true);
        Assert.Equal(["walking to Akara"], steps);
        Assert.Null(fixture.Walker.Current);
        Assert.Null(fixture.Walker.WalkingTo);
        Assert.Equal(["clear cursor"], legacy.Calls.Where(c => c != "describe").ToList());
    }

    [Fact]
    public async Task In_town_the_character_does_again_what_the_walk_was_for_once_the_character_is_there()
    {
        var (fixture, movement, _, _, steps) = Make();
        var town = new MapGrid(new MapLevel { Id = AreaId.PandemoniumFortress, Bounds = new Rect(0, 0, 40, 40), Collision = new CollisionMap(200, 200, new ushort[200 * 200]) });
        fixture.Reporter.Step = "putting their gold in the stash";
        await fixture.Walker.WalkToAsync(town, movement.At, arriveWithin: 2, fight: false);
        Assert.Equal(["putting their gold in the stash", "walking to Akara", "putting their gold in the stash"], steps);
    }

    [Fact]
    public async Task A_walk_inside_a_walk_has_its_own_session_and_keeps_the_outer_hit()
    {
        var (fixture, movement, legacy, _, _) = Make();
        var walker = fixture.Walker;
        var target = new Point(movement.At.X + 40, movement.At.Y);
        WalkSession? outer = null;
        var hitInside = false;
        // (A pick-up on the way: a walk to the item, then the character stands 2 from the target, where the path ends.)
        legacy.OnPickUp = async () =>
        {
            outer = walker.Current;
            walker.NoteHitWhileWalking();
            legacy.OnPickUp = null;
            // (The pick-up's callback awaited, the walk inside it too, as the bot's pick-up is since stage 64.)
            await walker.WalkToAsync(Open(), movement.At, arriveWithin: 2, fight: false, what: "a Rare Ring on the ground");
            hitInside = walker.HitWhileWalking;
            Assert.Same(outer, walker.Current);
            movement.At = new Point(target.X - 2, target.Y);
        };
        await walker.WalkToAsync(Open(), target, arriveWithin: 0, fight: true);
        Assert.NotNull(outer);
        Assert.Equal(target, outer!.Target);
        Assert.True(hitInside);
        Assert.NotNull(outer.Path);
        Assert.Equal(target, outer.Path![^1]);
        Assert.Null(walker.Current);
    }

    [Fact]
    public async Task A_new_walk_forgets_a_hit_noted_after_the_last()
    {
        var (fixture, movement, _, _, _) = Make();
        fixture.Walker.NoteHitWhileWalking();
        await fixture.Walker.WalkToAsync(Open(), movement.At, arriveWithin: 2, fight: true);
        Assert.False(fixture.Walker.HitWhileWalking);
    }

    [Fact]
    public async Task A_walk_ends_at_its_first_wait_when_its_token_is_cancelled_and_gives_its_session_back()
    {
        // (Stage 61: the walk is asynchronous; its token reaches the step's wait, and the session is the outer one's again.)
        var (fixture, movement, _, clock, _) = Make();
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        await Assert.ThrowsAsync<OperationCanceledException>(() => fixture.Walker.WalkToAsync(Open(), new Point(movement.At.X + 40, movement.At.Y),
            arriveWithin: 2, fight: false, cancellationToken: cancelled.Token));
        // (The first wait is the path search's, beside the flow, or the step's when the search was done first.)
        Assert.Contains(Assert.Single(clock.Waits), new[] { "FollowPath", "Walker.PathSearch" });
        Assert.Null(fixture.Walker.Current);
    }

    [Fact]
    public async Task No_path_is_stuck()
    {
        var (fixture, movement, _, _, _) = Make();
        // (A wall from 60 to 140: no way from 100 to 180... the character stands in it, so from the left side.)
        movement.At = new Point(10, 100);
        var error = await Assert.ThrowsAsync<D2Dotnet.Automation.World.NavigationStuckException>(() =>
            fixture.Walker.WalkToAsync(Walled(60, 140), new Point(180, 100), arriveWithin: 2, fight: false));
        Assert.Equal($"No path from {new Point(10, 100)} to {new Point(180, 100)}.", error.Message);
    }

    // ---- To and fro ----

    [Fact]
    public void Moves_that_undo_one_another_are_told_after_two_there_and_two_back_and_new_ground_is_not()
    {
        var walk = new ToAndFro();
        var (one, other) = (new Point(100, 100), new Point(110, 100));
        Assert.Equal([false, false, false, false, false, true], Enumerable.Range(0, 6).Select(i => walk.Moved(i % 2 == 0 ? one : other)));
        Assert.Equal((one, other), walk.Between);
        Assert.DoesNotContain(true, Enumerable.Range(0, 30).Select(i => walk.Moved(new Point(100 + 10 * i, 100))));
        // (Once back over their own steps, round a dead end, and on.)
        Assert.DoesNotContain(true, new[] { 360, 370, 380, 400, 410 }.Select(x => walk.Moved(new Point(x, 130))));
    }

    [Fact]
    public void Moves_back_from_an_errand_are_no_moves_to_and_fro()
    {
        var walk = new ToAndFro();
        var (one, chest) = (new Point(100, 100), new Point(110, 100));
        for (var i = 0; i < 12; i++)
        {
            Assert.False(walk.Moved(one));
            walk.Errand(one, chest);
            Assert.False(walk.Moved(chest));
        }

        // (An errand on the spot, a gold pile underfoot, changes nothing.)
        var still = new ToAndFro();
        Assert.Contains(true, Enumerable.Range(0, 6).Select(i =>
        {
            still.Errand(one, one with { X = one.X + 1 });
            return still.Moved(i % 2 == 0 ? one : chest);
        }).ToList());
    }

    [Fact]
    public async Task Without_Teleport_a_walk_to_and_fro_is_ended_in_a_few_moves()
    {
        MoveWorld? world = null;
        var takenBack = 0;
        // (Something takes them back each time a step of theirs gets them as far as 90: in their own moves, as in the game, not in
        // the walk's asking whether it is over, which comes as often as it can stop. Counted: the times it did, some five
        // steps to each of their moves; 33 for the six moves that tell to and fro, whether the walk's strides come through as
        // safe points or not, 17 December 2026. Without the check it goes on until the stall guard: hundreds.)
        void Step()
        {
            world!.StepTowardAim(12);
            if (world.At.X >= 90)
            {
                world.At = new Point(60, 100);
                takenBack++;
            }
        }

        var (fixture, movement, _, _, _) = Make(onKey: Step);
        world = movement;
        var error = await Assert.ThrowsAsync<D2Dotnet.Automation.World.NavigationStuckException>(() =>
            fixture.Walker.WalkToAsync(Open(), new Point(180, 100), arriveWithin: 2, fight: false, until: () => false));
        Assert.StartsWith("To and fro between ", error.Message, StringComparison.Ordinal);
        Assert.InRange(takenBack, 2, 40);
    }

    [Fact]
    public async Task Hops_that_take_them_to_and_fro_are_given_up_for_the_way_on_foot_and_it_is_kept_to()
    {
        var (walker, movement, landings, _) = Beside(resisted: 100, passing: false, lands: n => new Point(n % 2 == 0 ? 60 : 30, 100));
        movement.At = new Point(20, 100);
        await walker.WalkToAsync(Open(), new Point(180, 100), arriveWithin: 20, fight: true);
        Assert.InRange(landings.Count, 4, 10);
        Assert.True(movement.At.DistanceTo(new Point(180, 100)) <= 20);
    }

    // ---- Passing by a pack ----

    // (The Chaos Sanctuary, runs 2653 to 2698: a pack of fire immunes where a hop lands was not counted, and the character hopped among them.)
    [Theory]
    [InlineData(100)] // immune
    [InlineData(80)] // hardly hurt
    [InlineData(0)] // theirs to kill (run4026-4027: two at the next landing, fought from the entrance of the Chaos Sanctuary)
    public async Task Crossing_a_level_for_something_in_it_the_character_hops_round_a_pack_and_fights_none_of_it(int resisted)
    {
        var (walker, _, landings, fights) = Beside(resisted, passing: true);
        await walker.WalkToAsync(Open(), new Point(180, 100), arriveWithin: 20, fight: true);
        Assert.NotEmpty(landings);
        Assert.DoesNotContain(landings, p => p.DistanceTo(new Point(100, 100)) <= 8);
        Assert.Empty(fights());
    }

    [Theory]
    [InlineData(80, true, true)] // on the way to something: hopped on past them
    [InlineData(80, false, false)] // the level cleared for its monsters: fought first
    [InlineData(40, true, true)] // theirs to kill, but not what the character came for
    [InlineData(100, false, true)] // immune: never stopped for
    public void What_the_character_can_hurt_is_stopped_for_only_where_the_monsters_are_what_the_character_came_for(int resisted, bool passing, bool hopsOn)
    {
        var (walker, movement, _, _) = Beside(resisted, passing);
        movement.At = new Point(90, 100);
        Assert.Equal(hopsOn, walker.TeleportTravel(movement.Player()));
    }

    // (The Ruined Fane, run 2712: hopped to and fro for five minutes at a wall with one the character came for behind it.)
    [Theory]
    [InlineData(false, false)] // in sight: fought before the next hop
    [InlineData(true, true)] // behind a wall with no short way round: the fight leaves it, so the character hops on
    public void What_the_fight_would_leave_behind_a_wall_is_not_stopped_for(bool wall, bool hopsOn)
    {
        var (walker, movement, _, _) = Beside(resisted: 40, passing: false);
        movement.At = new Point(90, 100);
        movement.Grid = wall ? Walled(93, 96) : Open();
        Assert.Equal(hopsOn, walker.TeleportTravel(movement.Player()));
    }

    [Fact]
    public void One_behind_a_wall_is_gone_to_where_it_is_in_a_clear_line()
    {
        // (A wall from 93 to 96 with a gap at its lower end.)
        var cells = new ushort[200 * 200];
        for (var y = 0; y < 150; y++)
            for (var x = 93; x < 96; x++)
                cells[y * 200 + x] = CollisionMap.BlockPlayer;
        var grid = new MapGrid(new MapLevel { Id = AreaId.BloodMoor, Bounds = new Rect(0, 0, 40, 40), Collision = new CollisionMap(200, 200, cells) });
        var (character, monster) = (new Point(85, 100), new Point(102, 100));
        Assert.False(ThreatTracker.InReach(grid, character, monster, 0.75f));
        // A clear line over lava counts only as far as a cast flies (28 off: the way nearer led far round, run3877).
        var lava = new MapGrid(new MapLevel { Id = AreaId.BloodMoor, Bounds = new Rect(0, 0, 40, 40), Collision = new CollisionMap(200, 200, cells) });
        lava.Overlay(new Rect(0, 0, 200, 200), cells);
        Assert.True(ThreatTracker.InReach(lava, character, monster, 0.75f));
        Assert.False(ThreatTracker.InReach(lava, character, new Point(113, 100), 0.75f));
        var spot = Assert.IsType<Point>(LevelExplorer.SpotToFightFrom(grid, character, monster));
        Assert.True(spot.X >= 93 && spot.DistanceTo(monster) <= 15 && grid.IsLineClear(spot, monster, 0.75f));
        Assert.Null(LevelExplorer.SpotToFightFrom(Walled(93, 96), character, monster));
    }

    // A walker at 20 who hops, and a pack of four at 100 on their way to 180; where the character landed, and the fights asked for.
    private static (Walker Walker, MoveWorld Movement, List<Point> Landings, Func<List<string>> Fights) Beside(int resisted, bool passing, Func<int, Point>? lands = null)
    {
        var pack = new List<Monster>();
        for (var i = 0; i < 4; i++)
            pack.Add(new Monster { Id = new UnitId((uint)(i + 1)), Class = MonsterId.DoomKnight, Position = new Point(99 + i, 99 + i % 3), Stats = new StatList([new Stat(StatId.Life, 100)]) });
        var movement = new MoveWorld { At = new Point(20, 100) };
        var (errands, clock, reporter, input) = (new WalkErrands(), new FakeClock(), new Reporter(), new MovementTests.Input());
        input.OnKey = _ => movement.StepTowardAim(12);
        var landings = new List<Point>();
        // (The character lands where the cast is aimed: "screen 105,100", or "aim ..." for one along the walking path.)
        input.OnRightClick = () =>
        {
            var at = movement.Calls.Last(c => c.Contains(',', StringComparison.Ordinal)).Split(' ')[1].Split(',');
            Assert.True(landings.Count < 40, $"The character hops for ever: {string.Join(' ', landings.TakeLast(12))}.");
            landings.Add(movement.At = lands?.Invoke(landings.Count) ?? new Point(int.Parse(at[0], System.Globalization.CultureInfo.InvariantCulture), int.Parse(at[1], System.Globalization.CultureInfo.InvariantCulture)));
        };
        var looks = 0;
        var reader = new GameReader(new GameProcess(new NoMemory()), new GameDatabase(new NoFiles()), default(GameOffsets))
        {
            Source = new Reads(movement)
            {
                Monsters = () =>
                {
                    // (The pack is never killed: a walk that stops for it would go on for ever.)
                    Assert.True(++looks < 2_000, "The character stops for the pack.");
                    return pack;
                },
            },
        };
        var monsters = new MonsterQueries(reader, new GameDatabase(new NoFiles()), System.Reflection.DispatchProxy.Create<IActMap, FakeGame.NoCombat>(),
            new Lazy<IHurtCheck>(() => new Resists(resisted)));
        var teleport = movement.Teleport(new Caster(), input, reader, clock);
        var walk = movement.Walk(input, () => new KeyBindings { ForceMove = new KeyBinding(new Key(0x46, 0), default) }, reader, clock, reporter);
        Walker? made = null;
        var roles = errands.Roles(movement, () => made!, clock, [teleport], field: new D2Dotnet.Automation.Survival.FieldMode { Clearing = true, Passing = passing });
        var walker = made = new Walker(movement.Heart, monsters, movement.Panels, reader, clock, reporter, movement.Planner(new Window(), clock), teleport, walk,
            new InterjectionRunner([]), new DoorService(movement.Heart, movement, RecordingBus.Over(new FakeNavigation().Objects), reader, clock), new StuckChain([]), roles);
        movement.Walker = walker;
        return (walker, movement, landings, () => [.. errands.Calls.Where(c => c.StartsWith("fight", StringComparison.Ordinal))]);
    }

    private sealed class Resists(int percent) : IHurtCheck, IHurtShare
    {
        public bool CanHurt(MainPlayer player, Monster monster) => percent < 95;

        public int Resisted(MainPlayer player, Monster monster) => percent;
    }

    [Theory]
    [InlineData(true, false, 0, 0, true)] // on foot
    [InlineData(true, true, 0, 0, false)] // hopping past them
    [InlineData(true, true, 1, 0, true)] // one who hops, on foot in a corridor a monster fills
    [InlineData(true, true, 1, 3, false)] // fought three times already
    [InlineData(false, false, 1, 0, false)] // a walk that fights nothing
    public void What_fills_the_way_is_looked_for_on_foot_and_by_one_who_hops_once_a_step_failed(bool fight, bool hops, int failures, int fought, bool looks) =>
        Assert.Equal(looks, Walker.LooksForWalled(fight, hops, failures, fought));

    [Theory]
    [InlineData(3, 10, 10, true, true)] // none gone in three fights
    [InlineData(2, 10, 10, true, false)] // tried again first
    [InlineData(3, 10, 8, true, false)] // the blasts of the dead get them
    [InlineData(3, 10, 10, false, false)] // one the character can hurt, or a mercenary at them
    public void A_way_held_by_what_none_of_their_skills_hurts_is_given_up_in_this_game(int fought, int before, int now, bool held, bool givenUp) =>
        Assert.Equal(givenUp, Walker.HeldForGood(fought, before, now, held));

    // (With no warp by the trip's end the walk threw, and every gold hunt ended there: run4251 12:20:01, 27 December 2026.)
    [Fact]
    public void A_trip_is_to_a_way_in_only_where_a_warp_is_by_its_end()
    {
        Assert.Null(Walker.WayInAt(new Point(100, 100), []));
        Assert.Null(Walker.WayInAt(new Point(100, 100), [new Point(140, 100)]));
        Assert.Equal(new Point(103, 100), Walker.WayInAt(new Point(100, 100), [new Point(106, 100), new Point(103, 100), new Point(140, 100)]));
    }

    // ---- The danger cost and the monsters on the way ----

    [Fact]
    public void Danger_is_up_to_3_next_to_a_monster_nothing_from_10_and_at_most_15_for_a_pack()
    {
        Assert.Equal(3f, Walker.Danger(new Point(0, 0), [new Point(0, 0)]), 3);
        // (Near one that stuns, any walk: less, and never more than a pack's worth.)
        Assert.Equal(6f, Walker.Stunning(new Point(0, 0), [new Point(0, 0)]));
        Assert.Equal(0f, Walker.Stunning(new Point(0, 0), [new Point(8, 0)]));
        Assert.Equal(12f, Walker.Stunning(new Point(0, 0), [.. Enumerable.Repeat(new Point(1, 0), 8)]));
        // (A barricade's gate: five subtiles across.)
        Assert.Equal([6f, 6f, 0f], new[] { 0, 2, 3 }.Select(x => Walker.Shut(new Point(x, 0), [new Point(0, 0)])));
        Assert.Equal(0f, Walker.Danger(new Point(0, 0), [new Point(10, 0)]));
        Assert.Equal(1.5f + 0.6f, Walker.Danger(new Point(0, 0), [new Point(5, 0), new Point(8, 0)]), 3);
        Assert.Equal(15f, Walker.Danger(new Point(0, 0), [.. Enumerable.Repeat(new Point(1, 0), 8)]));
    }

    // (27 s round the temple from the High Council, 60 steps from the stairs; run4369 18:54:31, 28 December 2026.)
    [Theory]
    [InlineData(1, 60, false)] // one beside the only short way: past it, not a hundred steps round
    [InlineData(8, 20, true)] // a pack in it, and a way round close by: round them
    public void A_walk_without_a_fight_goes_round_a_monster_for_some_steps_and_not_for_a_hundred(int monsters, int gap, bool round)
    {
        // A wall along the way, open at the start's own height, where the monsters stand, and some steps to the side.
        var grid = MoveWorld.OpenGrid();
        for (var y = 0; y < 200; y++)
        {
            if (Math.Abs(y - 100) > 2 && Math.Abs(y - 100 - gap) > 2)
                grid.Block(new Point(100, y), radius: 0);
        }

        var pack = Enumerable.Range(0, monsters).Select(i => new Point(100 + i % 3, 99 + i / 3)).ToList();
        var way = grid.FindPath(new Point(80, 100), new Point(120, 100), p => Walker.Danger(p, pack));

        Assert.Equal(round, Assert.IsAssignableFrom<IReadOnlyList<Point>>(way).Any(p => p.Y > 100 + gap - 4));
    }

    // (Past Burning Souls 20 steps off, 91 % to 49 % of the character's life in 2 s; run4472 23:40:43, 29 December 2026.)
    [Theory]
    [InlineData(200, true)] // the open: round their fire
    [InlineData(2, false)] // a lane: through it all the same
    public void A_walk_without_a_fight_keeps_out_of_the_fire_of_those_who_hit_hard_from_afar(int wide, bool round)
    {
        Assert.Equal(1.5f, Walker.UnderFire(new Point(0, 0), [new Point(0, 0)]), 3);
        Assert.Equal(0f, Walker.UnderFire(new Point(0, 0), [new Point(22, 0)]));
        Assert.Equal(6f, Walker.UnderFire(new Point(0, 0), [.. Enumerable.Repeat(new Point(1, 0), 8)]));
        var grid = MoveWorld.OpenGrid();
        for (var x = 0; x < 200; x++)
        {
            for (var y = 0; y < 200; y++)
            {
                if (Math.Abs(y - 100) > wide)
                    grid.Block(new Point(x, y), radius: 0);
            }
        }

        List<Point> souls = [new(100, 88), new(102, 86), new(98, 87)];
        var way = Assert.IsAssignableFrom<IReadOnlyList<Point>>(grid.FindPath(new Point(50, 100), new Point(150, 100), p => Walker.Danger(p, souls) + Walker.UnderFire(p, souls)));

        Assert.Equal(round, way.Min(p => souls.Min(m => p.DistanceTo(m))) > 15);
    }

    [Fact]
    public void No_monster_on_the_way_is_nothing()
    {
        var path = Enumerable.Range(0, 50).Select(i => new Point(100 + i, 100)).ToList();
        Assert.Null(Walker.MonstersOnWay(Open(), new Point(100, 100), [], path, path[^1]));
        Assert.Null(Walker.MonstersOnWay(Open(), new Point(100, 100), [new Point(110, 130)], path, path[^1]));
    }

    [Fact]
    public void Monsters_on_the_way_are_gone_round_in_the_open_and_fought_through_in_a_corridor()
    {
        var path = Enumerable.Range(0, 50).Select(i => new Point(100 + i, 100)).ToList();
        var monsters = new[] { new Point(110, 100), new Point(111, 100) };
        var open = Walker.MonstersOnWay(Open(), new Point(100, 100), monsters, path, path[^1]);
        Assert.Equal(2, open!.Value.Count);
        Assert.NotNull(open.Value.Around);
        Assert.DoesNotContain(open.Value.Around!.Take(25), p => monsters.Any(m => p.DistanceTo(m) < 2));

        // (A corridor 3 wide: no way round.)
        var corridor = Corridor(99, 101);
        var walled = Walker.MonstersOnWay(corridor, new Point(100, 100), monsters, path, path[^1]);
        Assert.Equal(2, walled!.Value.Count);
        Assert.Null(walled.Value.Around);
    }

    // (Walked against for 16 s, two steps beside a Strangler with the lava on the other side: run4502 08:11:35-08:11:53, 30 December 2026.)
    [Fact]
    public void A_gap_beside_a_monster_too_narrow_for_the_character_is_no_way_past_it()
    {
        var me = new Point(100, 101);
        var strangler = new Point(103, 100);
        // Of a lane five wide the monster leaves the character two subtiles on one side, one more than a single step needs: not enough for the character.
        var lane = Corridor(98, 102);
        var path = lane.FindPath(me, new Point(150, 102))!;
        Assert.True(Walker.MonstersOnWay(lane, me, [strangler], path, path[^1]) is { Around: null });
        Assert.True(SidestepStuckHandler.OnlyWayBy(lane, me, new Point(150, 102), new Point(102, 102), [strangler]));
        // Nor with one more, the last before the lava, where nobody stands (run4503 08:31:38, 30 December 2026).
        var edge = Corridor(98, 103);
        Assert.True(Walker.MonstersOnWay(edge, me, [strangler], edge.FindPath(me, new Point(150, 102))!, new Point(150, 102)) is { Around: null });
        // With another there is room, and a run past it takes that way.
        var wider = Corridor(98, 104);
        Assert.NotNull(Walker.MonstersOnWay(wider, me, [strangler], wider.FindPath(me, new Point(150, 102))!, new Point(150, 102))!.Value.Around);
        var run = wider.FindPath(me, new Point(150, 102), p => Walker.Danger(p, [strangler]) + Walker.Body(wider, p, [strangler], me, new Point(150, 102)))!;
        Assert.DoesNotContain(run, p => Walker.Closes(wider, p, strangler, me, new Point(150, 102)));
        // One they stand against already lets them go away from it.
        Assert.False(Walker.Stops(new Point(98, 101), new Point(101, 101), me));
    }

    // (A Zealot come up to them "filled the way" across open ground: run4461 21:16:03, 29 December 2026.)
    [Theory]
    [InlineData(99, false)] // behind them
    [InlineData(100, false)] // beside them
    [InlineData(101, true)] // before them: round it, or through it in a corridor
    public void One_who_stands_beside_the_character_is_on_the_way_only_when_before_them(int x, bool onIt)
    {
        var path = Enumerable.Range(0, 50).Select(i => new Point(100 + i, 100)).ToList();
        var at = new[] { new Point(x, x == 100 ? 101 : 100) };

        var open = Walker.MonstersOnWay(Open(), new Point(100, 100), at, path, path[^1]);

        Assert.Equal(onIt, open is not null);
        Assert.True(open is null || open.Value.Around is not null);
        Assert.Equal(onIt, Walker.MonstersOnWay(Corridor(99, 101), new Point(100, 100), at, path, path[^1]) is { Around: null });
    }

    // (run3946 19:54:43-19:54:48, 23 December 2026: to and fro in Jail Level 2 with monsters on both ways, then all the way by town.)
    [Fact]
    public void A_way_round_monsters_that_leads_back_to_where_they_went_round_others_is_none()
    {
        static List<Point> Way(int from, int step) => [.. Enumerable.Range(0, 30).Select(i => new Point(from + i * step, 100))];
        var session = new WalkSession(new Point(200, 200), "Akara");
        Assert.True(session.GoesRound(new Point(118, 100), Way(118, -1)));
        // (Looked at again on the same way, a few steps on: still the same.)
        Assert.True(session.GoesRound(new Point(116, 100), Way(116, -1)));
        Assert.True(session.GoesRound(new Point(111, 100), Way(111, -1)));
        // Back past where the character came from.
        Assert.False(session.GoesRound(new Point(104, 100), Way(104, 1)));
    }

    // (A spot behind the Scarabs in a lane: run4428 12:58:10, 29 December 2026.)
    [Theory]
    [InlineData(true, 90, true)]
    [InlineData(true, 115, false)] // behind them
    [InlineData(false, 115, true)] // room beside them
    public void Behind_monsters_in_a_lane_no_spot_is_reached(bool lane, int x, bool reached)
    {
        var at = new Point(100, 100);
        var ground = (lane ? Corridor(99, 101) : Open()).ReachablePast(at, [new Point(102, 100), new Point(106, 101)], new Rect(75, 75, 51, 51));
        Assert.Equal(reached, ground.Contains(new Point(x, 100)));
        Assert.Contains(at, ground);
    }

    // (Eight steps off and back again, four times, with the monsters left where they stood; run4428 12:55:56-12:56:02, 29 December 2026.)
    [Theory]
    [InlineData(8, false, false)]
    [InlineData(3, false, true)] // not left yet: the same way round, looked at again
    [InlineData(8, true, true)] // none of their skills hurts them: round again, run4429 13:06:51
    public void Back_where_they_went_round_monsters_the_same_ones_are_fought(int off, bool held, bool round)
    {
        static List<Point> Way(int from, int step) => [.. Enumerable.Range(0, 30).Select(i => new Point(from + i * step, 100))];
        var session = new WalkSession(new Point(200, 200), "Akara");
        Assert.True(session.GoesRound(new Point(118, 100), Way(118, -1)));
        session.At(new Point(118 - off, 100));
        Assert.Equal(round, session.GoesRound(new Point(118, 100), Way(118, -1), held));
    }

    // ---- Fixture ----

    private static InterjectionContext Context()
    {
        var (fixture, _, _, _, _) = Make();
        return new InterjectionContext(fixture.Walker, new WalkSession(new Point(1, 1), "Akara"), () => false);
    }

    private static InterjectionRunner Defaults(WalkErrands legacy, MoveWorld movement, IActivityReporter reporter, FakeClock clock) => new([
        Oncoming(legacy, movement, clock),
        new LootInterjection(new Lazy<D2Dotnet.Automation.Interaction.INearbyLoot>(legacy), reporter, clock),
        new ShrineAndChestInterjection(new Lazy<D2Dotnet.Automation.Interaction.INearbyObjects>(legacy), reporter, clock),
        new BeltRefillInterjection(legacy, reporter, clock),
    ]);

    // The oncoming threat's errand over the world's monsters (none immune), the library's threats and blacklist, and the
    // errands' fight and travel flag.
    private static OncomingThreatInterjection Oncoming(WalkErrands legacy, MoveWorld movement, FakeClock clock,
        Microsoft.Extensions.Logging.ILogger<OncomingThreatInterjection>? log = null, Engagement? engagement = null)
    {
        var blacklist = new TargetBlacklist(clock);
        return new OncomingThreatInterjection(movement.Heart, movement.Queries(hurts: true), legacy.Threats(movement, blacklist, clock), blacklist, legacy,
            RecordingBus.Over(legacy), clock, log) { Engagement = engagement };
    }

    private sealed record Fixture(Walker Walker, MoveWorld Movement, IActivityReporter Reporter);

    // A walker over the movement's fakes, with no interjection but the walk's pick-up (the errands').
    private static (Fixture Fixture, MoveWorld Movement, WalkErrands Legacy, FakeClock Clock, List<string> Steps) Make(Func<MainPlayer, GroundCosts?>? costs = null, Microsoft.Extensions.Logging.ILogger<Walker>? log = null, Action<string>? everyStep = null, Action? onKey = null)
    {
        var movement = new MoveWorld();
        var legacy = new WalkErrands();
        var clock = new FakeClock();
        var reporter = new Reporter();
        var steps = new List<string>();
        reporter.OnStep = s =>
        {
            everyStep?.Invoke(s);
            if (!s.Contains('(', StringComparison.Ordinal))
                steps.Add(s);
        };
        // (Where the character is going on the walk, for the hang probe, heard as the step it is part of.)
        reporter.OnWhere = w => everyStep?.Invoke($"{reporter.Step} ({w})");
        var reader = Reads.Reader(movement);
        var input = new MovementTests.Input { OnKey = _ => onKey?.Invoke() };
        var keys = new KeyBindings { ForceMove = new KeyBinding(new Key(0x46, 0), default) };
        var planner = movement.Planner(new Window(), clock);
        var teleport = movement.Teleport(new Caster(), input, reader, clock);
        var walk = movement.Walk(input, () => keys, reader, clock, reporter);
        // (Stage 31: the doors and the way out of a stall are the DoorService's and the StuckChain's, as in the bot.)
        var doors = new DoorService(movement.Heart, movement, RecordingBus.Over(new FakeNavigation().Objects), reader, clock);
        var stuck = new StuckChain([
            new DoorStuckHandler(doors, movement.Heart, reader),
            new HiddenWallStuckHandler(movement.Heart, legacy, [teleport]),
            new MercenaryInWayStuckHandler(movement.Heart, reader, walk, clock),
            new SidestepStuckHandler(movement.Heart, walk),
            new GiveUpStuckHandler(movement.Heart, legacy),
        ]);
        Walker? made = null;
        var walker = made = new Walker(movement.Heart, movement.Monsters, movement.Panels, reader, clock, reporter, planner, teleport, walk,
            new InterjectionRunner([new LootInterjection(new Lazy<D2Dotnet.Automation.Interaction.INearbyLoot>(legacy), reporter, clock)]), doors, stuck,
            legacy.Roles(movement, () => made!, clock), log) { Costs = costs };
        movement.Walker = walker;
        return (new Fixture(walker, movement, reporter), movement, legacy, clock, steps);
    }

    // An open level of 200 by 200 subtiles at the world's origin.
    private static MapGrid Open() => Walled(0, 0);

    private static MapGrid Walled(int from, int to)
    {
        var cells = new ushort[200 * 200];
        for (var y = 0; y < 200; y++)
            for (var x = from; x < to; x++)
                cells[y * 200 + x] = CollisionMap.BlockPlayer;
        return new MapGrid(new MapLevel { Id = AreaId.BloodMoor, Bounds = new Rect(0, 0, 40, 40), Collision = new CollisionMap(200, 200, cells) });
    }

    // Only the rows from top to bottom (inclusive) are open.
    internal static MapGrid Corridor(int top, int bottom)
    {
        var cells = new ushort[200 * 200];
        for (var y = 0; y < 200; y++)
            for (var x = 0; x < 200; x++)
                if (y < top || y > bottom)
                    cells[y * 200 + x] = CollisionMap.BlockPlayer;
        return new MapGrid(new MapLevel { Id = AreaId.BloodMoor, Bounds = new Rect(0, 0, 40, 40), Collision = new CollisionMap(200, 200, cells) });
    }

    private sealed class Errand(string name, int priority, List<string> log) : IInterjection
    {
        public bool Wanted { get; init; } = true;

        // (Stage 64: awaited, an errand's run inside it asynchronous.)
        public Func<Task>? Inside { get; set; }

        public int Priority => priority;

        public bool Wants(InterjectionContext context) => Wanted;

        public async Task RunAsync(InterjectionContext context, CancellationToken cancellationToken = default)
        {
            log.Add(name);
            if (Inside is not null)
                await Inside();
        }
    }

    private sealed class Reporter : IActivityReporter
    {
        private string _step = "";

        public Action<string>? OnStep { get; set; }

        public string Step
        {
            get => _step;
            set
            {
                _step = value;
                OnStep?.Invoke(value);
            }
        }

        private string _where = "";

        public Action<string>? OnWhere { get; set; }

        public string Where
        {
            get => _where;
            set
            {
                _where = value;
                OnWhere?.Invoke(value);
            }
        }

        public IDisposable Because(string reason) => new Nothing();

        public IReadOnlyList<string> Reasons => [];

        public string Why => "";

        public DateTime LastLogAt { get; set; }

        public void Logged()
        {
        }

        private sealed class Nothing : IDisposable
        {
            public void Dispose()
            {
            }
        }
    }

    private sealed class Caster : ISkillCaster
    {
        public int? KeyFor(SkillId skill) => 0x74;

        public Task<RightSkillSelection> SelectRightAsync(MainPlayer player, SkillId skill, SkillSelectTiming timing, string why,
            CancellationToken cancellationToken = default) => Task.FromResult(RightSkillSelection.Selected);

        public Task<bool> PressOrCastAsync(MainPlayer player, SkillId skill, int key, Action aim, string why,
            CancellationToken cancellationToken = default) => Task.FromResult(false);
    }

    private sealed class Window : IClientArea
    {
        public (int X, int Y, int Width, int Height) ClientArea() => (0, 0, 1280, 720);
    }

    // The reads the walk makes of the game: them, the panels, the objects and the monsters.
    private sealed class Reads(MoveWorld legacy) : IGameReadSource
    {
        public Func<List<Monster>>? Monsters { get; init; }

        public static GameReader Reader(MoveWorld legacy) =>
            new(new GameProcess(new NoMemory()), new GameDatabase(new NoFiles()), default(GameOffsets)) { Source = new Reads(legacy) };

        public T Read<T>(string read) => (T)(read switch
        {
            "Save" => null,
            "MainPlayer" => legacy.Player(),
            "Hover" => null,
            "Menus" => default(OpenMenus),
            "Objects" => (object)new List<GameObject>(),
            "Monsters" => Monsters?.Invoke() ?? [],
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
