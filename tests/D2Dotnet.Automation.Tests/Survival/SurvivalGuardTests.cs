using System.Collections.Concurrent;
using System.Diagnostics;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.Tests.Session;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using Microsoft.Extensions.DependencyInjection;

namespace D2Dotnet.Automation.Tests.Survival;

/// <summary>
/// No wait leaves her without her potions and the flight rules: whatever the bot waits for, her life is looked at meanwhile.
/// (Travincal, 2026-12-14, 19:22:39: 5.6 s in the wait after a click on the stairs, 80% to dead, a rejuvenation in the belt.)
/// </summary>
public sealed class SurvivalGuardTests
{
    // (On the pool, as the bot's flow is: xunit's own threads are no safe point's.)
    private static readonly TimeSpan AtMost = TimeSpan.FromMilliseconds(300);

    /// <summary>The kinds of waits there are: every other (warps, portals, waypoints, townspeople, pick-ups, loads) is one of them.</summary>
    [Theory]
    [InlineData("one long wait")]
    [InlineData("a blocking one")]
    [InlineData("until something")]
    [InlineData("short ones, the game read between")]
    [InlineData("short ones, her read between")]
    public Task Her_life_falling_in_a_wait_is_drunk_for_within_300_ms(string kind) => Task.Run(async () =>
    {
        // (The quickest of some: a loaded machine's timers come late now and then, a wait without the guard never drinks.)
        var quickest = TimeSpan.MaxValue;
        for (var attempt = 0; attempt < 4 && quickest > AtMost; attempt++)
            quickest = await DrunkAfterAsync(kind) is var after && after < quickest ? after : quickest;
        Assert.True(quickest <= AtMost, $"first drunk {quickest} after it fell");
    });

    private static async Task<TimeSpan> DrunkAfterAsync(string kind)
    {
        using var f = new Fixture();
        var clock = f.Services.GetRequiredService<GameClock>();
        using var scope = clock.BeatOn(f.Services.GetRequiredService<WaitHeartbeat>());
        await clock.DelayAsync(TimeSpan.FromMilliseconds(250), "Test");
        Assert.Empty(f.Input.Keys);

        f.Life(40);
        var over = TimeSpan.FromSeconds(1.2);
        var begun = Stopwatch.StartNew();
        switch (kind)
        {
            case "one long wait":
                await clock.DelayAsync(over, "Test");
                break;
            case "a blocking one":
                clock.Sleep(over, "Test");
                break;
            case "until something":
                await clock.UntilAsync(() => false, over, "Test");
                break;
            case "short ones, the game read between":
                while (begun.Elapsed < over && f.Game.Reader.ReadMainPlayer() is not null)
                    await clock.DelayAsync(TimeSpan.FromMilliseconds(25), "Test");
                break;
            default:
                while (begun.Elapsed < over && f.Her.Player().Area == AreaId.BloodMoor)
                    await clock.DelayAsync(TimeSpan.FromMilliseconds(25), "Test");
                break;
        }

        Assert.NotEmpty(f.Input.Keys);
        return f.Input.Keys.First().At - f.FellAt;
    }

    [Fact]
    public Task A_flight_ends_the_wait_and_is_not_thrown_again_on_her_way_out() => Task.Run(async () =>
    {
        using var f = new Fixture();
        var clock = f.Services.GetRequiredService<GameClock>();
        using var scope = clock.BeatOn(f.Services.GetRequiredService<WaitHeartbeat>());
        f.Policy.Says = new SurvivalDecision(SurvivalAction.LeaveGame, "Life is at 10%.");
        var begun = Stopwatch.StartNew();
        await Assert.ThrowsAsync<LowLifeException>(async () => await clock.DelayAsync(TimeSpan.FromSeconds(20), "Test"));
        Assert.True(begun.Elapsed < TimeSpan.FromSeconds(5));
        await clock.DelayAsync(TimeSpan.FromMilliseconds(400), "leaving the game");
    });

    /// <summary>A belt key between a click's press and its release, with Shift held, gives her potion to the mercenary.</summary>
    [Fact]
    public Task Nothing_is_drunk_while_an_input_is_being_sent_nor_in_town() => Task.Run(async () =>
    {
        using var f = new Fixture();
        var clock = f.Services.GetRequiredService<GameClock>();
        using var scope = clock.BeatOn(f.Services.GetRequiredService<WaitHeartbeat>());
        f.Life(40);
        f.Input.OnClick = () => clock.Sleep(TimeSpan.FromMilliseconds(400), "the click's rest");
        f.Services.GetRequiredService<IGameInput>().ShiftLeftClick();
        Assert.Empty(f.Input.Keys);

        f.Game.Player = f.Game.Player! with { Area = AreaId.RogueEncampment };
        await clock.DelayAsync(TimeSpan.FromMilliseconds(400), "Test");
        Assert.Empty(f.Input.Keys);

        f.Game.Player = f.Game.Player! with { Area = AreaId.BloodMoor };
        await clock.DelayAsync(TimeSpan.FromMilliseconds(400), "Test");
        Assert.NotEmpty(f.Input.Keys);
    });

    private sealed class Fixture : IDisposable
    {
        public Fixture()
        {
            Game = new FakeGame
            {
                Player = FakeGame.Alive(AreaId.BloodMoor, life: 70) with { Class = CharacterClass.Sorceress },
                Keys = new KeyBindings { UseBelt = [.. Enumerable.Range(0x31, 4).Select(k => new KeyBinding(new Key((byte)k, 0), default))] },
            };
            Services = TestHost.Over(Game, s =>
            {
                s.AddSingleton(new ClockOptions { BeatOnWait = true }).AddSingleton<IActMap>(new Act1()).AddSingleton(FakeGame.NoCombatQueries(Game.Reader)).AddSingleton<ISurvivalPolicy>(Policy);
                s.AddSingleton<IGameInput>(sp => new InstrumentedGameInput(Input, sp.GetRequiredService<GameStateGeneration>()));
                s.AddSingleton(sp => new HeartbeatPlayer(sp.GetRequiredService<IGameState>(), sp.GetRequiredService<Heartbeat>()));
            });
        }

        public FakeGame Game { get; }

        public ServiceProvider Services { get; }

        public HeartbeatPlayer Her => Services.GetRequiredService<HeartbeatPlayer>();

        public KeysSent Input { get; } = new();

        public Policy Policy { get; } = new();

        public DateTime FellAt { get; private set; }

        public void Life(int percent)
        {
            Game.Player = FakeGame.Alive(AreaId.BloodMoor, percent) with { Class = CharacterClass.Sorceress };
            FellAt = DateTime.UtcNow;
        }

        public void Dispose() => Services.Dispose();
    }

    // Drinks from the first column below half her life, once a second.
    private sealed class Policy : ISurvivalPolicy
    {
        public SurvivalDecision? Says { get; set; }

        public SurvivalDecision Evaluate(SurvivalContext context) => Says
            ?? (context.Life < 50 && context.Now - context.Timers.LastPotion > TimeSpan.FromSeconds(1)
                ? new SurvivalDecision(SurvivalAction.DrinkHealing) { Need = PotionType.Healing, BeltPotion = new Item { Location = ItemLocation.Belt } }
                : SurvivalDecision.Continue);
    }

    private sealed class KeysSent : IGameInput
    {
        public ConcurrentQueue<(int Key, DateTime At)> Keys { get; } = [];

        public Action? OnClick { get; set; }

        public void AimAt((int X, int Y) screen)
        {
        }

        public void LeftClick() => OnClick?.Invoke();

        public void RightClick() => OnClick?.Invoke();

        public void ShiftLeftClick() => OnClick?.Invoke();

        public void RightClickStandingStill() => OnClick?.Invoke();

        public void PressKey(int virtualKey) => Keys.Enqueue((virtualKey, DateTime.UtcNow));

        public void ShiftPressKey(int virtualKey) => OnClick?.Invoke();

        public void TypeText(string text)
        {
        }

        public T Peek<T>((int X, int Y) screen, Func<T> read) => read();
    }

    private sealed class Act1 : IActMap
    {
        public GeneratedAct Act => new() { Levels = [new MapLevel { Id = AreaId.BloodMoor }] };

        public GeneratedAct? KnownAct => Act;
    }
}
