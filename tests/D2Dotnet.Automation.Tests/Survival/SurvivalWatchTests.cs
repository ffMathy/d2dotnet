using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.Tests.Session;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Survival;

/// <summary>The look at their life on a thread of its own.</summary>
public sealed class SurvivalWatchTests
{
    // (The process ended by it as the character left the Countess's game: run4411 08:28:39, 29 December 2026.)
    [Fact]
    public void A_game_left_while_the_watch_looks_ends_neither_the_watch_nor_the_process()
    {
        var looks = 0;
        using var looked = new ManualResetEventSlim();
        var game = new FakeGame
        {
            ReadMenus = () =>
            {
                if (Interlocked.Increment(ref looks) == 3)
                    looked.Set();
                throw new NotInGameException();
            },
        };
        using var watch = new SurvivalWatch(new Lazy<SurvivalCheck>(() => throw new InvalidOperationException("No check is made here.")), new Heartbeat([], new CachedGameState(game.Reader, new GameStateGeneration())), game.Reader,
            new Lazy<InstrumentedGameInput?>(() => null), new FakeClock());
        watch.Start();
        Assert.True(looked.Wait(TimeSpan.FromSeconds(20)));
    }
}
