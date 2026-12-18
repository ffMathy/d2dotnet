using D2Dotnet.Automation.Session;

namespace D2Dotnet.Automation.Tests.Session;

/// <summary>Stage 26 of the architecture's migration: the new game for want of a route, once per process (Bot._newGameForRoute).</summary>
public sealed class NewGameFallbackBudgetTests
{
    [Fact]
    public void The_new_game_is_taken_once_and_never_given_back()
    {
        var budget = new NewGameFallbackBudget();
        Assert.False(budget.Used);
        Assert.True(budget.TryTake());
        Assert.True(budget.Used);
        Assert.False(budget.TryTake());
        Assert.False(budget.TryTake());
    }

    [Fact]
    public void Of_many_threads_at_once_one_takes_it()
    {
        var budget = new NewGameFallbackBudget();
        var taken = 0;
        Parallel.For(0, 64, _ =>
        {
            if (budget.TryTake())
                Interlocked.Increment(ref taken);
        });
        Assert.Equal(1, taken);
    }
}
