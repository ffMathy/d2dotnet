using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Goals;
using D2Dotnet.Automation.Tests.Movement;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Goals;

/// <summary>A quest waits while the place it is fought in is too dangerous for her as she is, by numbers and for any class.</summary>
public sealed class SafePlacePolicyTests
{
    private static readonly ActivityContext Context = new(new ActivityReporter());

    private static MainPlayer Her(int level, int cold, int fire = 75, int life = 100) => new()
    {
        // (The stats as the game has them: Nightmare takes 40 off.)
        Stats = new StatList([new Stat(StatId.Level, level), new Stat(StatId.MaxLife, 800), new Stat(StatId.Life, life), new Stat(StatId.ColdResist, cold + 40), new Stat(StatId.FireResist, fire + 40)]),
    };

    // A place whose monsters do cold damage: what they take falls with the resistance.
    private static double Cold(MainPlayer her, AreaId area) => area == AreaId.ChaosSanctuary ? 1.0 * (100 - Math.Min(75, (her.GetStat(StatId.ColdResist) ?? 0) - 40)) / 100 : 0.1;

    private static (SafePlacePolicy Policy, ListLogger<SafePlacePolicy> Logger) Policy(Func<MainPlayer> her, LifeTaken? taken = null)
    {
        var logger = new ListLogger<SafePlacePolicy>();
        return (new SafePlacePolicy(new Level(40), new PlaceDanger(taken ?? Cold), () => Difficulty.Nightmare, her, logger), logger);
    }

    [Fact]
    public void Diablo_waits_for_the_resistance_that_makes_his_place_safe_and_says_so()
    {
        var her = Her(65, cold: -9);
        var (policy, logger) = Policy(() => her);
        var diablo = new GoalFakes.StepActivity("Diablo", QuestId.Act4TerrorsEnd);
        Assert.Equal(66, policy.RequiredLevel(diablo, Context));
        Assert.Equal("Diablo waits: cold resistance -9, 45 wanted", policy.Why(diablo));

        Assert.Equal(66, policy.RequiredLevel(diablo, Context));
        Assert.Equal(["Diablo waits: cold resistance -9, 45 wanted (they take 109% of her life in one fight now)."], logger.Lines);

        // The ring that gives it, put on: he does not wait, whatever her level.
        her = Her(60, cold: 45);
        Assert.Equal(40, policy.RequiredLevel(diablo, Context));
        Assert.Null(policy.Why(diablo));
    }

    [Fact]
    public void She_is_judged_with_her_life_full_and_a_safe_place_does_not_wait()
    {
        double seen = 0;
        var (policy, _) = Policy(() => Her(65, cold: 0, life: 10), (her, _) =>
        {
            seen = her.GetStat(StatId.Life) ?? 0;
            return 0.59;
        });
        Assert.Equal(40, policy.RequiredLevel(new GoalFakes.StepActivity("Diablo", QuestId.Act4TerrorsEnd), Context));
        Assert.Equal(800, seen);
        // A quest fought nowhere hard is not judged.
        seen = 0;
        Assert.Equal(40, policy.RequiredLevel(new GoalFakes.StepActivity("Cain", QuestId.Act1TheSearchForCain), Context));
        Assert.Equal(0, seen);
    }

    [Fact]
    public void Where_no_resistance_is_enough_the_panel_tells_what_they_take()
    {
        var (policy, _) = Policy(() => Her(65, cold: 75), (_, _) => 0.8);
        var baal = new GoalFakes.StepActivity("Baal", QuestId.Act5EveOfDestruction);
        Assert.Equal(66, policy.RequiredLevel(baal, Context));
        Assert.Equal("Baal waits: the monsters there take 80% of her life in one fight", policy.Why(baal));
    }

    private sealed class Level(int level) : IRequiredLevelPolicy
    {
        public int RequiredLevel(IActivity activity, ActivityContext context) => level;

        public void Record(IActivity activity, TryOutcome outcome)
        {
        }
    }
}
