using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Persistence;
using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Automation.Tests.Movement;
using D2Dotnet.Game;
using Microsoft.Extensions.Time.Testing;

namespace D2Dotnet.Automation.Tests.Goals;

/// <summary>
/// Where the character levels, by what an area gives (2026-12-14): the experience over the time its trips took, the way back
/// included; a flight at the end of a trip that gave a good part of a level does not count against the area, a death does.
/// </summary>
public sealed class LevellingWorthTests
{
    private static readonly DateTime Start = new(2026, 12, 14, 6, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void A_flight_after_a_trip_that_gave_a_good_part_of_a_level_does_not_count_and_a_death_does()
    {
        var memory = new AreaDifficultyMemory(new LevellingFundsFarmingTests.MemoryStore());
        for (var trip = 0; trip < 3; trip++)
        {
            memory.TripBegins(AreaId.RiverOfFlame, Start.AddMinutes(5 * trip));
            memory.TripEnds(2_130_000, 0.3, Start.AddMinutes(5 * trip + 3));
            Assert.Equal(DrivenOutCount.WorthIt, memory.DrivenOut(AreaId.RiverOfFlame, 60));
        }

        Assert.False(memory.IsTooHard(AreaId.RiverOfFlame, 60));
        // Killed: it counts, whatever the trip gave.
        Assert.Equal(DrivenOutCount.FirstTime, memory.DrivenOut(AreaId.RiverOfFlame, 60, died: true));
        // Out with next to nothing: it counts.
        memory.TripBegins(AreaId.RiverOfFlame, Start.AddMinutes(20));
        memory.TripEnds(99_000, 0.015, Start.AddMinutes(20.5));
        Assert.Equal(DrivenOutCount.TooHard, memory.DrivenOut(AreaId.RiverOfFlame, 60));
    }

    [Fact]
    public void An_area_s_rate_has_the_way_back_in_it_but_not_a_quest_in_between()
    {
        var memory = new AreaDifficultyMemory(new LevellingFundsFarmingTests.MemoryStore());
        memory.TripBegins(AreaId.ChaosSanctuary, Start);
        memory.TripEnds(400_000, 0.06, Start.AddMinutes(1));
        Assert.Null(memory.RateOf(AreaId.ChaosSanctuary)); // (one trip says little)
        memory.TripBegins(AreaId.ChaosSanctuary, Start.AddMinutes(3));
        memory.TripEnds(400_000, 0.06, Start.AddMinutes(4));
        Assert.Equal(800_000 / 4.0, memory.RateOf(AreaId.ChaosSanctuary)!.Value, 1.0);
        // An hour of quests before the next trip: five minutes of it are the area's.
        memory.TripBegins(AreaId.RiverOfFlame, Start.AddMinutes(64));
        Assert.Equal(800_000 / 9.0, memory.RateOf(AreaId.ChaosSanctuary)!.Value, 1.0);
    }

    [Fact]
    public void What_an_area_gave_is_known_after_a_restart_at_the_same_level_and_difficulty_for_some_hours()
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var difficulty = Difficulty.Nightmare;
            AreaDifficultyMemory Started() => new(new LevellingFundsFarmingTests.MemoryStore())
            {
                Yields = new AreaYieldFileStore(new DataFolder(folder)), Who = () => ("Them", difficulty),
            };
            var before = Started();
            before.Recall(66, Start);
            for (var trip = 0; trip < 2; trip++)
            {
                before.TripBegins(AreaId.GreatMarsh, Start.AddMinutes(5 * trip));
                before.TripEnds(100_000, 0.01, Start.AddMinutes(5 * trip + 4));
            }

            var after = Started();
            Assert.Null(after.RateOf(AreaId.GreatMarsh));
            after.Recall(66, Start.AddHours(1));
            Assert.Equal(200_000 / 9.0, after.RateOf(AreaId.GreatMarsh)!.Value, 1.0);
            // Another difficulty: other monsters, and nothing known of them.
            difficulty = Difficulty.Hell;
            after.Recall(66, Start.AddHours(1));
            Assert.Null(after.RateOf(AreaId.GreatMarsh));
            difficulty = Difficulty.Nightmare;
            // A level on, or hours later, it is tried again.
            var (levelled, later) = (Started(), Started());
            levelled.Recall(67, Start.AddHours(1));
            later.Recall(66, Start.AddHours(7));
            Assert.Null(levelled.RateOf(AreaId.GreatMarsh));
            Assert.Null(later.RateOf(AreaId.GreatMarsh));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void A_level_on_what_an_area_gave_is_forgotten_and_how_long_a_trip_takes_is_not()
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            AreaDifficultyMemory Started() => new(new LevellingFundsFarmingTests.MemoryStore())
            {
                Yields = new AreaYieldFileStore(new DataFolder(folder)), Who = () => ("Them", Difficulty.Nightmare),
            };
            var memory = Started();
            memory.Recall(66, Start);
            Assert.Null(memory.TripTo(AreaId.GreatMarsh));
            for (var trip = 0; trip < 2; trip++)
            {
                memory.TripBegins(AreaId.GreatMarsh, Start.AddMinutes(4 * trip));
                memory.TripEnds(100_000, 0.01, Start.AddMinutes(4 * trip + 4));
            }

            // Levelled without a restart, and then one trip elsewhere: kept across a restart too.
            memory.Recall(67, Start.AddMinutes(8));
            Assert.Null(memory.RateOf(AreaId.GreatMarsh));
            memory.TripBegins(AreaId.RuinedFane, Start.AddMinutes(8));
            memory.TripEnds(10_000, 0.01, Start.AddMinutes(9));
            var after = Started();
            after.Recall(67, Start.AddMinutes(10));
            foreach (var one in new[] { memory, after })
            {
                Assert.Null(one.RateOf(AreaId.GreatMarsh));
                Assert.Equal(4, one.TripTo(AreaId.GreatMarsh)!.Value.TotalMinutes, 0.01);
                Assert.Equal(1, one.TripTo(AreaId.RuinedFane)!.Value.TotalMinutes, 0.01);
                // Where the character has not been: as long as the three trips took.
                Assert.Equal(3, one.TripTo(AreaId.RiverOfFlame)!.Value.TotalMinutes, 0.01);
            }
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [GoldenFact]
    public void A_place_is_ranked_by_what_it_gives_a_minute_the_trip_with_it()
    {
        var data = GoldenGame.Install!.Data;
        var bot = new LevellingFundsFarmingTests.FakeLevelling
        {
            Me = LevellingFundsFarmingTests.Character(67, AreaId.KurastDocks), Town = AreaId.KurastDocks, Act = new() { Act = ActId.Act3, Difficulty = Difficulty.Nightmare }, Safe = _ => true,
        };
        var memory = new AreaDifficultyMemory(new LevellingFundsFarmingTests.MemoryStore());
        void Trips(AreaId area, double experience, double minutes)
        {
            for (var trip = 0; trip < 2; trip++)
            {
                memory.TripBegins(area, Start);
                memory.TripEnds(experience, 0.01, Start.AddMinutes(minutes));
                memory.TripBegins(AreaId.DenOfEvil, Start.AddMinutes(minutes));
            }
        }

        Trips(AreaId.FlayerJungle, 70_000, 3);
        var selector = bot.Selector(data, memory);
        // Measured there; elsewhere the tables over the time the known trips took.
        Assert.Equal(70_000 / 3.0, selector.PerMinute(AreaId.FlayerJungle, 67), 1.0);
        Assert.Equal(selector.ExperienceOf(AreaId.RiverOfFlame, 67) / 3.0, selector.PerMinute(AreaId.RiverOfFlame, 67), 1.0);
        foreach (var area in new[] { AreaId.RiverOfFlame, AreaId.CityOfTheDamned, AreaId.PlainsOfDespair, AreaId.DuranceOfHateLevel2, AreaId.FlayerJungle, AreaId.DisusedReliquary })
            Console.WriteLine($"GIVES {area} {selector.ExperienceOf(area, 67):0} {selector.PerMinute(area, 67):0}");
        Assert.True(selector.PerMinute(AreaId.RiverOfFlame, 67) > selector.PerMinute(AreaId.FlayerJungle, 67));
    }

    [Fact]
    public void After_the_best_area_the_next_is_gone_on_to_only_while_it_beats_the_best_over_a_cycle_with_its_new_game()
    {
        // Run2727's: the City 500,000 a minute over 2-minute trips; with 45 s besides its cycle is 364,000 a minute.
        List<(AreaId, double)> worth = [(AreaId.CityOfTheDamned, 500_000), (AreaId.RiverOfFlame, 280_000), (AreaId.ChaosSanctuary, 400_000)];
        Assert.Equal([AreaId.CityOfTheDamned, AreaId.ChaosSanctuary], LevellingAreaSelector.WorthGoingOn(worth, 2, 0.75).Select(l => l.Item1));
        // A dear new game: the River too.
        Assert.Equal(3, LevellingAreaSelector.WorthGoingOn(worth, 2, 2).Count);
    }

    [Fact]
    public async Task The_character_levels_where_it_gives_the_most_and_leaves_what_gives_much_less()
    {
        var bot = new LevellingFundsFarmingTests.FakeLevelling { Me = At(0) };
        var memory = new AreaDifficultyMemory(new LevellingFundsFarmingTests.MemoryStore());
        // The Sanctuary, the hardest, gave a third of what the River does.
        for (var trip = 0; trip < 2; trip++)
        {
            memory.TripBegins(AreaId.ChaosSanctuary, Start.AddMinutes(10 * trip));
            memory.TripEnds(1000, 0.01, Start.AddMinutes(10 * trip + 4));
            memory.TripBegins(AreaId.RiverOfFlame, Start.AddMinutes(10 * trip + 5));
            memory.TripEnds(3000, 0.03, Start.AddMinutes(10 * trip + 9));
        }

        var time = new FakeTimeProvider(new DateTimeOffset(Start.AddMinutes(20)));
        var logger = new ListLogger<LevellingActivity>();
        bot.LevelAfterExploring[AreaId.RiverOfFlame] = 11;
        var levelling = new LevellingActivity(bot.Roles, new LevellingFundsFarmingTests.FakeAreas([AreaId.RiverOfFlame, AreaId.ChaosSanctuary]), memory, logger, time);
        await levelling.LevelUpAsync(11);
        Assert.Equal(["travel RiverOfFlame", "explore RiverOfFlame", "points"], bot.Log);
        Assert.Contains(logger.Lines, l => l.StartsWith("Not levelling in ChaosSanctuary", StringComparison.Ordinal));

        static MainPlayer At(int experience) => LevellingFundsFarmingTests.Character(10, AreaId.PandemoniumFortress) with
        {
            Stats = new StatList([new Stat(StatId.Level, 10), new Stat(StatId.Experience, experience)]),
        };
    }

    [GoldenFact]
    public void Mephisto_s_lair_is_no_place_to_level()
    {
        var data = GoldenGame.Install!.Data;
        var bot = new LevellingFundsFarmingTests.FakeLevelling { Me = LevellingFundsFarmingTests.Character(60, AreaId.PandemoniumFortress) };
        bot.ActsBeenIn.UnionWith([ActId.Act2, ActId.Act3, ActId.Act4]);
        foreach (var level in data.Levels.Where(l => l.Act == ActId.Act3))
            bot.Waypoints.Add(level.Id);
        var easier = bot.Selector(data, new AreaDifficultyMemory(new LevellingFundsFarmingTests.MemoryStore())).EasierThan([AreaId.RiverOfFlame], 60);
        Assert.NotEmpty(easier);
        Assert.DoesNotContain(AreaId.DuranceOfHateLevel3, easier);
    }

    [Fact]
    public void Where_the_monsters_are_judged_no_flight_closes_a_place_and_a_death_does()
    {
        var memory = new AreaDifficultyMemory(new LevellingFundsFarmingTests.MemoryStore()) { DangerIsJudged = true };
        for (var flight = 0; flight < 3; flight++)
            Assert.Equal(DrivenOutCount.Judged, memory.DrivenOut(AreaId.DuranceOfHateLevel2, 66));
        Assert.False(memory.IsTooHard(AreaId.DuranceOfHateLevel2, 66));
        Assert.Equal(DrivenOutCount.TooHard, memory.DrivenOut(AreaId.DuranceOfHateLevel2, 66, died: true));
        Assert.True(memory.IsTooHard(AreaId.DuranceOfHateLevel2, 66));
        Assert.False(memory.IsTooHard(AreaId.DuranceOfHateLevel2, 67));
    }
}
