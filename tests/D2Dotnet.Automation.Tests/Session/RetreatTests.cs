using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Session;

/// <summary>
/// Stage 26 of the architecture's migration: the retreat (Bot.Retreat, IsAvoided, QuickReturn and the retreat under way, moved
/// verbatim into <see cref="Retreat"/>): the portal else the walk, the avoidance of an area left twice within three
/// minutes (never a town or a hit-and-run level), and out of the game when there is no way home.
/// </summary>
public sealed class RetreatTests
{
    // (Stage 69, step 7: was the ILegacyRetreat seam's fake; the retreat's collaborators, the portal home, the travel and
    // the healer, recorded.)
    private sealed class Legacy : ITraveler
    {
        public AreaId Here { get; set; } = AreaId.BlackMarsh;

        public bool PortalWorks { get; set; } = true;

        public bool Route { get; set; } = true;

        public List<string> Calls { get; } = [];

        public List<CancellationToken> Tokens { get; } = [];

        public Func<bool>? SeenRetreating { get; set; }

        public List<bool> RetreatingSeen { get; } = [];

        public AreaId Town => AreaId.RogueEncampment;

        public MainPlayer Player() => FakeGame.Alive(Here);

        public Task<bool> TownPortalHomeAsync(string why, CancellationToken cancellationToken = default)
        {
            Tokens.Add(cancellationToken);
            return Task.FromResult(TownPortalHome(why));
        }

        public bool TownPortalHome(string why)
        {
            Calls.Add($"portal: {why}");
            RetreatingSeen.Add(SeenRetreating?.Invoke() ?? false);
            if (PortalWorks)
                Here = Town;
            return PortalWorks;
        }

        public bool HasRouteToTown(AreaId from) => Route;

        public Task GoToAsync(Point target, int arriveWithin, Func<bool>? until = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException("No walk as a traveller is asked here.");

        public Task TravelToAsync(AreaId area, bool fight = true, CancellationToken cancellationToken = default)
        {
            Tokens.Add(cancellationToken);
            TravelTo(area, fight);
            return Task.CompletedTask;
        }

        public void TravelTo(AreaId area, bool fight)
        {
            Calls.Add($"travel to {area}, fight {fight}");
            Here = area;
        }

        public Task HealInTownAsync(int below = 90, CancellationToken cancellationToken = default)
        {
            Assert.Equal(90, below);
            HealInTown();
            return Task.CompletedTask;
        }

        public void HealInTown() => Calls.Add("heal");
    }

    private static (Retreat Retreat, Legacy Legacy, FakeClock Clock) Make()
    {
        var legacy = new Legacy();
        var clock = new FakeClock();
        var retreat = new Retreat(new RetreatOptions(), clock, legacy.Player, RecordingBus.Over(legacy), new Lazy<ITraveler>(legacy));
        legacy.SeenRetreating = () => retreat.Retreating;
        return (retreat, legacy, clock);
    }

    // (Radament of Hell, a quest's boss in a level no act boss is in: run4327 08:24:20, 28 December 2026.)
    [Fact]
    public async Task A_level_with_a_portal_standing_for_a_boss_is_fought_hit_and_run_until_the_boss_is_dead_or_the_game_over()
    {
        var tracker = new PortalTracker();
        var legacy = new Legacy();
        var retreat = new Retreat(new RetreatOptions(), new FakeClock(), legacy.Player, RecordingBus.Over(legacy), new Lazy<ITraveler>(legacy)) { BossLevel = () => tracker.BossLevel };
        Assert.True(retreat.IsHitAndRun(AreaId.CatacombsLevel4));
        Assert.False(retreat.IsHitAndRun(AreaId.SewersLevel3Act2));
        tracker.StandsForABoss(AreaId.SewersLevel3Act2);
        // (Taken home and back: the boss is there still.)
        tracker.Forget();
        Assert.True(retreat.IsHitAndRun(AreaId.SewersLevel3Act2));
        Assert.False(retreat.IsHitAndRun(AreaId.SewersLevel2Act2));
        tracker.StandsForABoss(null);
        Assert.False(retreat.IsHitAndRun(AreaId.SewersLevel3Act2));
        tracker.StandsForABoss(AreaId.SewersLevel3Act2);
        await tracker.BeforeLeavingAsync(default!);
        Assert.False(retreat.IsHitAndRun(AreaId.SewersLevel3Act2));
    }

    // (Palace Cellar level 2 in Hell, left at 42 to 58 % six times, all of it back each time: run4331-4332, 28 December 2026.)
    [Fact]
    public async Task A_level_the_game_was_left_in_for_their_life_is_fought_hit_and_run_in_the_next_games()
    {
        var tracker = new PortalTracker();
        var legacy = new Legacy();
        var retreat = new Retreat(new RetreatOptions(), new FakeClock(), legacy.Player, RecordingBus.Over(legacy), new Lazy<ITraveler>(legacy)) { WasDrivenOutOf = tracker.WasDrivenOutOf };
        Assert.False(retreat.IsHitAndRun(AreaId.PalaceCellarLevel2));
        tracker.DrivenOutOf(AreaId.PalaceCellarLevel2);
        await tracker.BeforeLeavingAsync(default!);
        await tracker.AfterEnteringAsync(default!);
        Assert.True(retreat.IsHitAndRun(AreaId.PalaceCellarLevel2));
        Assert.False(retreat.IsHitAndRun(AreaId.PalaceCellarLevel1));
        // (Its portal comes along there, and in every level for one who walks through Hell; never to the Ancients, whom it turns to stone.)
        Assert.True(tracker.ComesAlong(AreaId.PalaceCellarLevel2));
        tracker.DrivenOutOf(AreaId.ArreatSummit);
        Assert.False(tracker.ComesAlong(AreaId.ArreatSummit));
        Assert.True(new PortalTracker { FromTheFirstVisit = () => true }.ComesAlong(AreaId.AncientsWay));
        Assert.False(new PortalTracker { FromTheFirstVisit = () => true }.ComesAlong(AreaId.ArreatSummit));
        // (And run through by one who only passes through it, as one behind a boss is; no other.)
        Assert.True(tracker.IsRunThrough(AreaId.PalaceCellarLevel2));
        Assert.False(tracker.IsRunThrough(AreaId.DuranceOfHateLevel1));
        tracker.BehindABoss(AreaId.DuranceOfHateLevel1);
        Assert.True(retreat.IsHitAndRun(AreaId.DuranceOfHateLevel1));
        Assert.True(tracker.IsRunThrough(AreaId.DuranceOfHateLevel1));
        Assert.False(tracker.IsBehindABoss(AreaId.PalaceCellarLevel2));
        // (Driven out of two runs too: fought through the next time, still hit and run, and run through again after that. Not one behind a boss: run through always.)
        tracker.DrivenOutOf(AreaId.PalaceCellarLevel2);
        Assert.True(tracker.IsRunThrough(AreaId.PalaceCellarLevel2));
        Assert.False(tracker.IsFoughtThrough(AreaId.PalaceCellarLevel2));
        tracker.DrivenOutOf(AreaId.PalaceCellarLevel2);
        Assert.False(tracker.IsRunThrough(AreaId.PalaceCellarLevel2));
        Assert.True(tracker.IsFoughtThrough(AreaId.PalaceCellarLevel2));
        Assert.True(retreat.IsHitAndRun(AreaId.PalaceCellarLevel2));
        tracker.DrivenOutOf(AreaId.PalaceCellarLevel2);
        Assert.True(tracker.IsRunThrough(AreaId.PalaceCellarLevel2));
        tracker.DrivenOutOf(AreaId.DuranceOfHateLevel1);
        tracker.DrivenOutOf(AreaId.DuranceOfHateLevel1);
        Assert.True(tracker.IsRunThrough(AreaId.DuranceOfHateLevel1));
        tracker.DrivenOutOf(AreaId.LutGholein);
        Assert.False(retreat.IsHitAndRun(AreaId.LutGholein));
    }

    // (Out of the game on the first visit to the Outer Steppes and the Jail in Hell, no portal in sight; run4376 20:19:27, run4377 20:35:43, 28 December 2026.)
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Where_every_level_is_too_much_for_one_who_walks_their_portal_comes_along_from_the_first_visit_on(bool every)
    {
        var tracker = new PortalTracker { FromTheFirstVisit = () => every };

        Assert.Equal(every, tracker.ComesAlong(AreaId.OuterSteppes));
        Assert.Equal(every, tracker.BroughtAlong);
        Assert.False(tracker.ComesAlong(AreaId.PandemoniumFortress));
        // (Fought through all the same: only where the character was driven out is it run past.)
        Assert.False(tracker.IsRunThrough(AreaId.OuterSteppes));
        tracker.DrivenOutOf(AreaId.OuterSteppes);
        Assert.True(tracker.ComesAlong(AreaId.OuterSteppes));
    }

    // (The Outer Steppes and the Plains of Despair run through, and a stand at the entrance of the City of the Damned; run4471 23:33:15, 29 December 2026.)
    [Fact]
    public async Task A_level_come_to_at_a_run_is_run_through_as_well_until_they_are_driven_out_of_it()
    {
        var tracker = new PortalTracker();
        Assert.False(tracker.IsRunThrough(AreaId.CityOfTheDamned));
        tracker.RunsPast(AreaId.PlainsOfDespair);
        Assert.True(tracker.IsRunThrough(AreaId.CityOfTheDamned));
        Assert.False(tracker.IsRunThrough(AreaId.PandemoniumFortress));
        // (Driven out of that run twice: fought through the next time, however they come to it.)
        tracker.DrivenOutOf(AreaId.CityOfTheDamned);
        Assert.True(tracker.IsRunThrough(AreaId.CityOfTheDamned));
        // (Driven out of it on a run, and only then: the next keeps Fade on; run4525 16:51:43, 30 December 2026.)
        Assert.False(tracker.WasDrivenFromARunIn(AreaId.CityOfTheDamned));
        tracker.RunsPast(AreaId.CityOfTheDamned);
        tracker.DrivenOutOf(AreaId.CityOfTheDamned);
        Assert.True(tracker.WasDrivenFromARunIn(AreaId.CityOfTheDamned));
        tracker.RunsPast(AreaId.PlainsOfDespair);
        Assert.False(tracker.IsRunThrough(AreaId.CityOfTheDamned));
        tracker.DrivenOutOf(AreaId.CityOfTheDamned);
        Assert.True(tracker.IsRunThrough(AreaId.CityOfTheDamned));
        // (In a new game nothing has been run past yet.)
        await tracker.BeforeLeavingAsync(default!);
        await tracker.AfterEnteringAsync(default!);
        Assert.False(tracker.IsRunThrough(AreaId.RiverOfFlame));
    }

    // (Home from four runs in a row with the portal closed by those round it, and at a run again each time: run4554 00:17:04-00:22:59, 31 December 2026.)
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Two_runs_that_end_at_home_with_the_portal_closed_are_followed_by_a_fight(bool closed)
    {
        var tracker = new PortalTracker();
        tracker.RunsPast(AreaId.WorldstoneKeepLevel2);
        foreach (var _ in Enumerable.Range(0, 2))
        {
            Assert.True(tracker.IsRunThrough(AreaId.WorldstoneKeepLevel2));
            if (closed)
                tracker.ByTheGround(AreaId.WorldstoneKeepLevel2);
            else
                tracker.Remember(AreaId.WorldstoneKeepLevel2);
        }

        Assert.Equal(closed, tracker.IsFoughtThrough(AreaId.WorldstoneKeepLevel2));
        // (Home from the fight: what it killed stays dead, and it goes on.)
        tracker.ByTheGround(AreaId.WorldstoneKeepLevel2);
        Assert.Equal(closed, tracker.IsFoughtThrough(AreaId.WorldstoneKeepLevel2));
    }

    // (Home from two runs through the Crystalline Passage, then fought through it, and at a run again from then on: run4663 10:02:20-10:14:56, 2 January 2027.)
    [Theory]
    [InlineData(1, true)]
    [InlineData(2, false)]
    public async Task A_level_fought_through_after_two_runs_that_failed_is_fought_through_again(int failed, bool runs)
    {
        var tracker = new PortalTracker();
        tracker.Entered(AreaId.CrystallinePassage);
        tracker.RunsPast(AreaId.CrystallinePassage);
        foreach (var _ in Enumerable.Range(0, failed))
            tracker.ByTheGround(AreaId.CrystallinePassage);
        tracker.Entered(AreaId.FrozenRiver);
        Assert.Equal(runs, tracker.IsRunThrough(AreaId.CrystallinePassage));
        Assert.Equal(!runs, tracker.IsFoughtThrough(AreaId.CrystallinePassage));
        await tracker.BeforeLeavingAsync(default!);
        await tracker.AfterEnteringAsync(default!);
        Assert.Equal(!runs, tracker.IsFoughtThrough(AreaId.CrystallinePassage));
    }

    // (The Ancients' Way fought through twice, then run at five times and out of the game each time: run4531 18:07:21-18:20:23, 30 December 2026.)
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_level_is_gone_through_as_it_was_the_last_time_until_that_fails_twice_in_a_row(bool ran)
    {
        var tracker = new PortalTracker();
        tracker.Entered(AreaId.AncientsWay);
        if (ran)
            tracker.RunsPast(AreaId.AncientsWay);
        tracker.Entered(AreaId.ArreatSummit);
        await tracker.BeforeLeavingAsync(default!);
        await tracker.AfterEnteringAsync(default!);
        Assert.Equal(ran, tracker.IsRunThrough(AreaId.AncientsWay));
        Assert.Equal(!ran, tracker.IsFoughtThrough(AreaId.AncientsWay));
        tracker.DrivenOutOf(AreaId.AncientsWay);
        Assert.Equal(ran, tracker.IsRunThrough(AreaId.AncientsWay));
        // (Home by the portal and out of town again is no way through.)
        tracker.Entered(AreaId.AncientsWay);
        tracker.Entered(AreaId.Harrogath);
        tracker.Entered(AreaId.FrozenTundra);
        tracker.DrivenOutOf(AreaId.AncientsWay);
        // (Then by turns, as where nothing got through yet: a fight lost, a run next, and a second run before a fight.)
        Assert.True(tracker.IsRunThrough(AreaId.AncientsWay));
        tracker.DrivenOutOf(AreaId.AncientsWay);
        Assert.Equal(!ran, tracker.IsRunThrough(AreaId.AncientsWay));
    }

    [Fact]
    public async Task The_retreat_hands_its_token_to_the_portal_and_to_the_walk_home()
    {
        // (Stage 63: the portal home and the walk home awaited, the retreat's token passed down to both.)
        var (retreat, legacy, _) = Make();
        legacy.PortalWorks = false;
        using var source = new CancellationTokenSource();
        await retreat.ToTownAsync("Life is at 30%.", source.Token);
        Assert.Equal(["portal: Life is at 30%", "travel to RogueEncampment, fight False", "heal"], legacy.Calls);
        Assert.Equal([source.Token, source.Token], legacy.Tokens);
    }

    [Fact]
    public async Task The_level_left_is_told_before_the_portal_home()
    {
        var legacy = new Legacy();
        AreaId? told = null;
        var retreat = new Retreat(new RetreatOptions(), new FakeClock(), legacy.Player, RecordingBus.Over(legacy), new Lazy<ITraveler>(legacy))
        {
            Leaving = area =>
            {
                Assert.Empty(legacy.Calls);
                told = area;
            },
        };
        var from = legacy.Player().Area;
        await retreat.ToTownAsync("Life is at 30%.");
        Assert.Equal(from, told);
    }

    [Fact]
    public async Task By_portal_home_then_healed_and_retreating_only_meanwhile()
    {
        var (retreat, legacy, _) = Make();
        await retreat.ToTownAsync("Life is at 30%.");
        Assert.Equal(["portal: Life is at 30%", "heal"], legacy.Calls);
        Assert.Equal([true], legacy.RetreatingSeen);
        Assert.False(retreat.Retreating);
        Assert.False(retreat.QuickReturn);
    }

    [Fact]
    public async Task Without_a_portal_the_character_walks_home_fighting_nothing()
    {
        var (retreat, legacy, _) = Make();
        legacy.PortalWorks = false;
        await retreat.ToTownAsync("Life is at 30%.");
        Assert.Equal(["portal: Life is at 30%", "travel to RogueEncampment, fight False", "heal"], legacy.Calls);
    }

    [Fact]
    public async Task Without_a_portal_or_a_way_on_foot_the_character_leaves_the_game()
    {
        var (retreat, legacy, _) = Make();
        legacy.PortalWorks = false;
        legacy.Route = false;
        var low = await Assert.ThrowsAsync<LowLifeException>(() => retreat.ToTownAsync("Life is at 30%."));
        Assert.Equal("Life is at 30%. No town portal, and no way to town on foot from BlackMarsh.", low.Message);
        Assert.False(retreat.Retreating);
        Assert.DoesNotContain("heal", legacy.Calls);
    }

    [Fact]
    public async Task A_second_retreat_within_three_minutes_avoids_the_area_for_ten()
    {
        var (retreat, legacy, clock) = Make();
        await retreat.ToTownAsync("Hurt.");
        Assert.False(retreat.IsAvoided(AreaId.BlackMarsh));
        legacy.Here = AreaId.BlackMarsh;
        clock.Fake.Advance(TimeSpan.FromMinutes(2.9));
        await retreat.ToTownAsync("Hurt.");
        Assert.True(retreat.IsAvoided(AreaId.BlackMarsh));
        clock.Fake.Advance(TimeSpan.FromMinutes(9.9));
        Assert.True(retreat.IsAvoided(AreaId.BlackMarsh));
        clock.Fake.Advance(TimeSpan.FromMinutes(0.2));
        Assert.False(retreat.IsAvoided(AreaId.BlackMarsh));
    }

    [Fact]
    public async Task Errands_from_an_area_avoid_nothing_however_often()
    {
        var (retreat, legacy, _) = Make();
        for (var trip = 0; trip < 3; trip++)
        {
            legacy.Here = AreaId.BlackMarsh;
            await retreat.GoOnErrandAsync("Hardly a scroll left.");
        }

        legacy.Here = AreaId.BlackMarsh;
        await retreat.ToTownAsync("Hurt."); // (the first of its kind)
        Assert.False(retreat.IsAvoided(AreaId.BlackMarsh));
    }

    [Fact]
    public async Task Retreats_three_minutes_apart_or_from_other_areas_avoid_nothing()
    {
        var (retreat, legacy, clock) = Make();
        await retreat.ToTownAsync("Hurt.");
        legacy.Here = AreaId.BlackMarsh;
        clock.Fake.Advance(TimeSpan.FromMinutes(3));
        await retreat.ToTownAsync("Hurt.");
        Assert.False(retreat.IsAvoided(AreaId.BlackMarsh));
        legacy.Here = AreaId.TamoeHighland;
        await retreat.ToTownAsync("Hurt.");
        Assert.False(retreat.IsAvoided(AreaId.TamoeHighland));
        Assert.False(retreat.IsAvoided(AreaId.BlackMarsh));
    }

    [Fact]
    public async Task A_hit_and_run_level_is_never_avoided_and_its_town_visit_is_quick()
    {
        var (retreat, legacy, _) = Make();
        legacy.Here = AreaId.DurielsLair;
        await retreat.ToTownAsync("Hurt.");
        Assert.True(retreat.QuickReturn);
        legacy.Here = AreaId.DurielsLair;
        await retreat.ToTownAsync("Hurt.");
        Assert.False(retreat.IsAvoided(AreaId.DurielsLair));
        legacy.Here = AreaId.BlackMarsh;
        await retreat.ToTownAsync("Hurt.");
        Assert.False(retreat.QuickReturn);
    }

    [Fact]
    public async Task A_town_is_never_avoided()
    {
        var (retreat, legacy, _) = Make();
        legacy.Here = AreaId.RogueEncampment;
        await retreat.ToTownAsync("Hurt.");
        legacy.Here = AreaId.RogueEncampment;
        await retreat.ToTownAsync("Hurt.");
        Assert.False(retreat.IsAvoided(AreaId.RogueEncampment));
    }

    [Fact]
    public void The_default_hit_and_run_levels_are_the_bots()
    {
        // Bot.HitAndRun as it was (Bot.Tables.cs, deleted at stage 69's step 5, the bot's tables now these defaults):
        // BossLairs and Travincal; and Izual's level (22 December 2026: 103 s of fight lost with the game left), and Hephasto's (27 December 2026: six tries).
        AreaId[] bossLairs = [AreaId.CatacombsLevel4, AreaId.DurielsLair, AreaId.DuranceOfHateLevel3, AreaId.ChaosSanctuary,
            AreaId.ThroneOfDestruction, AreaId.WorldstoneChamber];
        Assert.True(new RetreatOptions().HitAndRunAreas.SetEquals([.. bossLairs, AreaId.Travincal, AreaId.PlainsOfDespair, AreaId.RiverOfFlame]));
        Assert.Equal(TimeSpan.FromMinutes(3), new RetreatOptions().RepeatWithin);
        Assert.Equal(TimeSpan.FromMinutes(10), new RetreatOptions().AvoidFor);
    }
}
