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
/// No wait leaves them without their potions and the flight rules: whatever the bot waits for, their life is looked at meanwhile.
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
    [InlineData("short ones, their read between")]
    public Task Their_life_falling_in_a_wait_is_drunk_for_within_300_ms(string kind) => Task.Run(async () =>
    {
        // (The quickest of some: a loaded machine's timers come late now and then, a wait without the guard never drinks.)
        var quickest = TimeSpan.MaxValue;
        for (var attempt = 0; attempt < 4 && quickest > AtMost; attempt++)
            quickest = await DrunkAfterAsync(kind) is var after && after < quickest ? after : quickest;
        Assert.True(quickest <= AtMost, $"first drunk {quickest} after it fell");
    });

    private static async Task<TimeSpan> DrunkAfterAsync(string kind)
    {
        await using var f = new Fixture();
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
                while (begun.Elapsed < over && f.Character.Player().Area == AreaId.BloodMoor)
                    await clock.DelayAsync(TimeSpan.FromMilliseconds(25), "Test");
                break;
        }

        Assert.NotEmpty(f.Input.Keys);
        return f.Input.Keys.First().At - f.FellAt;
    }

    [Fact]
    public Task A_flight_ends_the_wait_and_is_not_thrown_again_on_their_way_out() => Task.Run(async () =>
    {
        await using var f = new Fixture();
        var clock = f.Services.GetRequiredService<GameClock>();
        using var scope = clock.BeatOn(f.Services.GetRequiredService<WaitHeartbeat>());
        f.Policy.Says = new SurvivalDecision(SurvivalAction.LeaveGame, "Life is at 10%.");
        var begun = Stopwatch.StartNew();
        await Assert.ThrowsAsync<LowLifeException>(async () => await clock.DelayAsync(TimeSpan.FromSeconds(20), "Test"));
        Assert.True(begun.Elapsed < TimeSpan.FromSeconds(5));
        await clock.DelayAsync(TimeSpan.FromMilliseconds(400), "leaving the game");
    });

    /// <summary>
    /// A hop a beat cannot make waits for the bot's own check as long as the hop would take, then the way out instead.
    /// (run3534 12:37:23: out of potions and hemmed in at the Hellforge, a beat turned the hop into leaving the game at 76 %.)
    /// </summary>
    [Fact]
    public Task A_hop_wanted_in_a_wait_is_left_to_the_bot_for_as_long_as_the_hop_then_the_way_out_is_taken() => Task.Run(async () =>
    {
        await using var f = new Fixture();
        var clock = f.Services.GetRequiredService<GameClock>();
        using var scope = clock.BeatOn(f.Services.GetRequiredService<WaitHeartbeat>());
        // (The beat asks twice when the first answer is a hop: with the landing, then without it.)
        var asked = 0;
        f.Policy.By = _ => Interlocked.Increment(ref asked) % 2 == 1
            ? new SurvivalDecision(SurvivalAction.HopAway, "hemmed in") { Landing = new Point(1, 1) }
            : new SurvivalDecision(SurvivalAction.LeaveGame, "hemmed in, no healing potion left");
        // (Real time, on a machine that may be starved: never before the hop's half second, and out long before the wait's end.)
        var begun = Stopwatch.StartNew();
        await Assert.ThrowsAsync<LowLifeException>(async () => await clock.DelayAsync(TimeSpan.FromSeconds(60), "Test"));
        Assert.InRange(begun.Elapsed, TimeSpan.FromSeconds(0.45), TimeSpan.FromSeconds(30));
    });

    // (Of two looks that overlapped the later one put "under way" back, and no wait looked at their life again: dead with a rejuvenation in the belt; run4482 02:16:16,
    // 30 December 2026.)
    [Fact]
    public Task Two_looks_at_once_on_two_threads_leave_the_next_waits_looked_at() => Task.Run(async () =>
    {
        await using var f = new Fixture();
        var check = f.Services.GetRequiredService<SurvivalCheck>();
        using var deciding = new ManualResetEventSlim();
        using var goOn = new ManualResetEventSlim();
        f.Policy.By = _ =>
        {
            deciding.Set();
            goOn.Wait(TimeSpan.FromSeconds(10));
            return SurvivalDecision.Continue;
        };
        await Task.Delay(SurvivalCheck.AtLeastEvery * 2);
        // (On threads of their own: both block, and on a busy build machine the pool had none to give for 10 s.)
        static Task OnItsOwn(Action look) => Task.Factory.StartNew(look, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        var beat = OnItsOwn(() => check.CheckAtBeat(f.Game.Player!));
        Assert.True(deciding.Wait(TimeSpan.FromSeconds(10)));
        var before = check.Checks;
        var own = OnItsOwn(() => check.CheckAsync(f.Game.Player!).GetAwaiter().GetResult());
        Assert.True(SpinWait.SpinUntil(() => check.Checks > before, TimeSpan.FromSeconds(10)));
        await Task.Delay(50); // (Past the mark that a look is under way, and at the lock the beat's holds.)
        goOn.Set();
        await Task.WhenAll(beat, own);
        await Task.Delay(SurvivalCheck.AtLeastEvery * 2);
        Assert.True(check.DueAtBeat);
    });

    // (Four of the High Council dead and the game left at 64 %, in the middle of a Static Field: run4228 06:30:13, 27 December 2026.)
    [Fact]
    public Task With_a_town_portal_to_open_the_hop_not_made_becomes_the_way_home_not_out_of_the_game() => Task.Run(async () =>
    {
        await using var f = new Fixture();
        f.Game.Inventory = new Inventory { Items = [new Item { Id = new UnitId(77), Class = ItemId.ScrollOfTownPortal, Location = ItemLocation.Inventory }] };
        var clock = f.Services.GetRequiredService<GameClock>();
        using var scope = clock.BeatOn(f.Services.GetRequiredService<WaitHeartbeat>());
        var asked = 0;
        f.Policy.By = _ => Interlocked.Increment(ref asked) % 2 == 1
            ? new SurvivalDecision(SurvivalAction.HopAway, "hemmed in") { Landing = new Point(1, 1) }
            : new SurvivalDecision(SurvivalAction.LeaveGame, "hemmed in.");
        // (Three seconds were too few looks for a starved build machine, and none of them came after the hop's half second.)
        var home = await Assert.ThrowsAsync<NeedTownException>(async () => await clock.DelayAsync(TimeSpan.FromSeconds(60), "Test"));
        Assert.True(home.ForOwnLife);
    });

    // (27 % as it was decided, 33 % with the menu open and the hunt begun again there, 10 % five seconds later: run4201 01:00:52-01:00:57, 27 December 2026.)
    [Theory]
    [InlineData(27, true)]
    [InlineData(33, true)]
    [InlineData(59, true)]
    [InlineData(60, false)]
    public async Task A_leaving_is_called_off_only_once_they_are_not_hurt_any_more(int lifeAtTheMenu, bool leaves)
    {
        await using var f = new Fixture();
        var check = f.Services.GetRequiredService<SurvivalCheck>();
        f.Life(27);
        f.Policy.Says = new SurvivalDecision(SurvivalAction.LeaveGame, "Life is at 27%.");
        await Assert.ThrowsAsync<LowLifeException>(() => check.CheckAsync(f.Game.Player!));
        f.Life(lifeAtTheMenu);
        f.Policy.Says = SurvivalDecision.Continue;
        Assert.Equal(leaves, check.StillLeaving(f.Game.Player!));
    }

    /// <summary>A belt key between a click's press and its release, with Shift held, gives their potion to the mercenary.</summary>
    [Fact]
    public Task Nothing_is_drunk_while_an_input_is_being_sent_nor_in_town() => Task.Run(async () =>
    {
        await using var f = new Fixture();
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

    // The bot's flow busy without a wait or a read (a path searched): no beat, so only the survival watch looks.
    // (run2948 01:31:57; runs 2948-2950: up to 924 ms between two looks at their life while the bot searched a path.)
    private static void BusyWithoutABeat(TimeSpan over)
    {
        var begun = Stopwatch.StartNew();
        while (begun.Elapsed < over)
            Thread.SpinWait(1000);
    }

    private static SurvivalWatch Watch(Fixture f) => new(new Lazy<SurvivalCheck>(f.Services.GetRequiredService<SurvivalCheck>), f.Services.GetRequiredService<Heartbeat>(),
        f.Game.Reader, new Lazy<InstrumentedGameInput?>(() => f.Services.GetRequiredService<IGameInput>() as InstrumentedGameInput), f.Services.GetRequiredService<IGameClock>());

    [Fact]
    public Task While_the_bot_is_busy_without_a_beat_the_watch_drinks_for_them_within_300_ms() => Task.Run(async () =>
    {
        await using var f = new Fixture();
        using var watch = Watch(f);
        watch.Start();
        f.Life(40);
        BusyWithoutABeat(TimeSpan.FromSeconds(1));
        Assert.NotEmpty(f.Input.Keys);
        Assert.True(f.Input.Keys.First().At - f.FellAt <= AtMost, $"first drunk {f.Input.Keys.First().At - f.FellAt} after it fell");
    });

    [Fact]
    public Task A_flight_the_watch_decides_stops_the_game_holds_the_bots_clicks_and_is_thrown_at_the_next_beat() => Task.Run(async () =>
    {
        await using var f = new Fixture();
        using var watch = Watch(f);
        var clock = f.Services.GetRequiredService<GameClock>();
        using var scope = clock.BeatOn(f.Services.GetRequiredService<WaitHeartbeat>());
        var input = (InstrumentedGameInput)f.Services.GetRequiredService<IGameInput>();
        watch.Start();
        f.Policy.Says = new SurvivalDecision(SurvivalAction.LeaveGame, "Life is at 10%.");
        BusyWithoutABeat(TimeSpan.FromMilliseconds(600));
        Assert.Contains(f.Input.Keys, k => k.Key == VirtualKeys.Escape);
        Assert.True(input.Held);
        var clicks = 0;
        f.Input.OnClick = () => clicks++;
        input.LeftClick();
        Assert.Equal(0, clicks);
        await Assert.ThrowsAsync<LowLifeException>(async () => await clock.DelayAsync(TimeSpan.FromSeconds(60), "Test"));
        Assert.False(input.Held);
    });

    // (The test above failed so in CI, a50c3197, 23 December 2026: a beat between the watch's decision and its handing over.)
    [Fact]
    public Task A_beat_while_the_watch_opens_the_menu_waits_for_its_flight_and_lets_the_clicks_go() => Task.Run(async () =>
    {
        await using var f = new Fixture();
        var clock = f.Services.GetRequiredService<GameClock>();
        using var scope = clock.BeatOn(f.Services.GetRequiredService<WaitHeartbeat>());
        var input = (InstrumentedGameInput)f.Services.GetRequiredService<IGameInput>();
        var check = f.Services.GetRequiredService<SurvivalCheck>();
        f.Policy.Says = new SurvivalDecision(SurvivalAction.LeaveGame, "Life is at 10%.");
        Assert.NotNull(check.CheckOffThread(f.Game.Player!));
        var beat = Task.Run(async () => await Assert.ThrowsAsync<LowLifeException>(async () => await clock.DelayAsync(TimeSpan.FromSeconds(60), "Test")));
        BusyWithoutABeat(TimeSpan.FromMilliseconds(200));
        Assert.False(beat.IsCompleted);
        input.SendThenHold(i => i.PressKey(VirtualKeys.Escape), SurvivalWatch.HoldAtMost);
        check.PublishFlight();
        await beat;
        Assert.False(input.Held);
    });

    private sealed class Fixture : IAsyncDisposable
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

        public HeartbeatPlayer Character => Services.GetRequiredService<HeartbeatPlayer>();

        public KeysSent Input { get; } = new();

        public Policy Policy { get; } = new();

        public DateTime FellAt { get; private set; }

        public void Life(int percent)
        {
            Game.Player = FakeGame.Alive(AreaId.BloodMoor, percent) with { Class = CharacterClass.Sorceress };
            FellAt = DateTime.UtcNow;
        }

        public ValueTask DisposeAsync() => Services.DisposeAsync();
    }

    // Drinks from the first column below half their life, once a second.
    private sealed class Policy : ISurvivalPolicy
    {
        public SurvivalDecision? Says { get; set; }

        public Func<SurvivalContext, SurvivalDecision>? By { get; set; }

        public SurvivalDecision Evaluate(SurvivalContext context) => By?.Invoke(context) ?? Says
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
