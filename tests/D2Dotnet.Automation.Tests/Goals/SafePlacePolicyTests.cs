using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Goals;
using D2Dotnet.Automation.Tests.Combat;
using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Automation.Tests.Movement;
using D2Dotnet.Game;
using Xunit.Abstractions;

namespace D2Dotnet.Automation.Tests.Goals;

/// <summary>A quest waits while the place it is fought in is too dangerous for her as she is, by numbers and for any class.</summary>
public sealed class SafePlacePolicyTests(ITestOutputHelper output)
{
    private static readonly ActivityContext Context = new(new ActivityReporter());

    private static MainPlayer Her(int level, int cold, int fire = 75, int life = 100) => new()
    {
        // (The stats as the game has them: Nightmare takes 40 off.)
        Stats = new StatList([new Stat(StatId.Level, level), new Stat(StatId.MaxLife, 800), new Stat(StatId.Life, life), new Stat(StatId.ColdResist, cold + 40), new Stat(StatId.FireResist, fire + 40)]),
    };

    // A place whose monsters do cold damage: what they take falls with the resistance.
    private static double Cold(MainPlayer her, AreaId area) => area == AreaId.ChaosSanctuary ? PlaceDanger.TooMuch / 0.6 * (100 - Math.Min(75, (her.GetStat(StatId.ColdResist) ?? 0) - 40)) / 100 : 0.1;

    private static (SafePlacePolicy Policy, ListLogger<SafePlacePolicy> Logger) Policy(Func<MainPlayer> her, LifeTaken? taken = null)
    {
        var logger = new ListLogger<SafePlacePolicy>();
        return (new SafePlacePolicy(new Level(40), new PlaceDanger(taken ?? Cold), () => Difficulty.Nightmare, her, logger), logger);
    }

    [Fact]
    public void Diablo_is_tried_as_she_is_and_the_resistance_foreseen_short_is_said()
    {
        // (The user, 17 December 2026: "we should never chicken out just based on predictions".)
        var (policy, logger) = Policy(() => Her(65, cold: -9));
        var diablo = new GoalFakes.StepActivity("Diablo", QuestId.Act4TerrorsEnd);
        Assert.Equal(40, policy.RequiredLevel(diablo, Context));
        Assert.Equal(40, policy.RequiredLevel(diablo, Context));
        Assert.Equal(["Diablo: tried as she is, though cold resistance -9 is foreseen short of 45 (no more known)."], logger.Lines);
    }

    [Fact]
    public void A_place_she_has_fought_nothing_in_is_shut_from_less_than_one_she_knows()
    {
        var known = false;
        var danger = new PlaceDanger((_, _) => 1.6) { Fought = _ => known };
        Assert.NotNull(danger.TooDangerous(Her(65, cold: 0), AreaId.OuterSteppes, Difficulty.Nightmare));
        known = true;
        Assert.Null(danger.TooDangerous(Her(65, cold: 0), AreaId.OuterSteppes, Difficulty.Nightmare));
        Assert.Null(new PlaceDanger((_, _) => 1.4) { Fought = _ => false }.TooDangerous(Her(65, cold: 0), AreaId.OuterSteppes, Difficulty.Nightmare));
    }

    [Fact]
    public void She_is_judged_with_her_life_full_and_a_safe_place_does_not_wait()
    {
        double seen = 0;
        var (policy, _) = Policy(() => Her(65, cold: 0, life: 10), (her, _) =>
        {
            seen = her.GetStat(StatId.Life) ?? 0;
            return 1.99;
        });
        Assert.Equal(40, policy.RequiredLevel(new GoalFakes.StepActivity("Diablo", QuestId.Act4TerrorsEnd), Context));
        Assert.Equal(800, seen);
        // A quest fought nowhere hard is not judged.
        seen = 0;
        Assert.Equal(40, policy.RequiredLevel(new GoalFakes.StepActivity("Cain", QuestId.Act1TheSearchForCain), Context));
        Assert.Equal(0, seen);
    }

    [Fact]
    public void Where_no_resistance_is_enough_what_they_take_is_said_and_she_goes()
    {
        var (policy, logger) = Policy(() => Her(65, cold: 75), (_, _) => 2.2);
        var baal = new GoalFakes.StepActivity("Baal", QuestId.Act5EveOfDestruction);
        Assert.Equal(40, policy.RequiredLevel(baal, Context));
        Assert.Equal(["Baal: tried as she is, though the monsters there are foreseen to take 220% of her life in one fight (no more known)."], logger.Lines);
    }

    [Fact]
    public void Where_only_all_of_them_would_do_the_one_that_helps_most_is_named()
    {
        // Fire and cold alike: neither alone brings it under, both do; cold takes the more off.
        var (policy, logger) = Policy(() => Her(65, cold: 0, fire: 35), (her, _) =>
            PlaceDanger.TooMuch / 0.6 * (0.2 + (0.6 * (75 - Math.Min(75, (her.GetStat(StatId.ColdResist) ?? 0) - 40)) / 75) + (0.45 * (75 - Math.Min(75, (her.GetStat(StatId.FireResist) ?? 0) - 40)) / 40)));
        var diablo = new GoalFakes.StepActivity("Diablo", QuestId.Act4TerrorsEnd);
        Assert.Equal(40, policy.RequiredLevel(diablo, Context));
        Assert.StartsWith("Diablo: tried as she is, though cold resistance 0 is foreseen short of 75", Assert.Single(logger.Lines));
    }

    [GoldenFact]
    public void The_chaos_sanctuary_and_the_durance_wait_for_her_and_the_tombs_do_not()
    {
        var her = ThreatAssessmentTests.Sorceress65(AreaId.KurastDocks);
        her = her with
        {
            Stats = new StatList([.. her.Stats.Where(s => s.Id is not (StatId.FireResist or StatId.ColdResist or StatId.LightningResist or StatId.PoisonResist)),
                new Stat(StatId.FireResist, 63 + 40), new Stat(StatId.ColdResist, -9 + 40), new Stat(StatId.LightningResist, 26 + 40), new Stat(StatId.PoisonResist, 21 + 40)]),
        };
        var threats = ThreatAssessmentTests.Threat(Difficulty.Nightmare, healing: 31);
        var danger = new PlaceDanger(threats);
        foreach (var area in (AreaId[])[AreaId.DuranceOfHateLevel1, AreaId.DuranceOfHateLevel2, AreaId.Travincal, AreaId.OuterSteppes, AreaId.PlainsOfDespair, AreaId.CityOfTheDamned,
            AreaId.RiverOfFlame, AreaId.ChaosSanctuary, AreaId.BloodyFoothills, AreaId.FrigidHighlands, AreaId.FrozenRiver, AreaId.HallsOfVaught, AreaId.ThroneOfDestruction])
            output.WriteLine($"{area}: {danger.TooDangerous(her, area, Difficulty.Nightmare)?.ToString() ?? "safe"}; packs {threats.AssessArea(her, area).Packs.Reason}; encounter {threats.AssessArea(her, area).Encounter.Reason}");
        var watch = System.Diagnostics.Stopwatch.StartNew();
        for (var i = 0; i < 10; i++)
            threats.AssessArea(her, AreaId.ChaosSanctuary);
        output.WriteLine($"one place's assessment: {watch.ElapsedMilliseconds / 10.0} ms");
        Assert.NotNull(danger.TooDangerous(her, AreaId.ChaosSanctuary, Difficulty.Nightmare));
        Assert.NotNull(danger.TooDangerous(her, AreaId.DuranceOfHateLevel1, Difficulty.Nightmare));
        Assert.NotNull(danger.TooDangerous(her, AreaId.DuranceOfHateLevel2, Difficulty.Nightmare));
        Assert.Null(danger.TooDangerous(her, AreaId.TalRashasTomb1, Difficulty.Nightmare));
    }

    private sealed class Level(int level) : IRequiredLevelPolicy
    {
        public int RequiredLevel(IActivity activity, ActivityContext context) => level;

        public void Record(IActivity activity, TryOutcome outcome)
        {
        }
    }
}
