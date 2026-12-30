using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Time.Testing;

namespace D2Dotnet.Automation.Tests.World;

/// <summary>
/// The game state and the heartbeat of stage 16 of the architecture's migration: the state caches each part for one generation
/// (moved on by a clock wait, an input sent, an invalidation); the heartbeat runs its guards in order on one read of
/// the player; each guard does what its part of Bot.Player() did (End, the death, the arrival, the stuck watchdog,
/// whose rule is checked against Bot.cs's WatchForStuck, kept verbatim here).
/// </summary>
public sealed partial class HeartbeatTests
{
    // The parts of the game a test sets, counting the reads that reach it.
    private sealed class PartsSource : IGameReadSource
    {
        public MainPlayer? Player { get; set; }

        public OpenMenus Menus { get; set; }

        public IReadOnlyList<Monster> Monsters { get; set; } = [];

        public Dictionary<string, int> Reads { get; } = new(StringComparer.Ordinal);

        public T Read<T>(string read)
        {
            Reads[read] = Reads.GetValueOrDefault(read) + 1;
            object? value = read switch
            {
                "Save" => null,
                "MainPlayer" => Player,
                "Menus" => Menus,
                "Monsters" => Monsters,
                "Objects" => (IReadOnlyList<GameObject>)[],
                "Quests" => (IReadOnlyDictionary<QuestId, QuestStatus>)new Dictionary<QuestId, QuestStatus>(),
                "Inventory" => new Inventory(),
                "Snapshot" => new GameSnapshot { Player = Player, Menus = Menus },
                _ => throw new InvalidOperationException($"No {read} in this test."),
            };
            return (T)value!;
        }
    }

    private sealed class NoMemory : IProcessMemory
    {
        public uint ProcessId => 0;

        public nuint ModuleBaseAddress => 0;

        public uint ModuleSize => 0;

        public bool TryRead(nuint address, Span<byte> buffer) => false;

        public void Dispose()
        {
        }
    }

    private sealed class Key : IStopKey
    {
        public bool IsPressed { get; set; }
    }

    private sealed class Probe(int order, List<string> ran, Action<HeartbeatContext>? check = null) : IHeartbeatGuard
    {
        public int Order => order;

        public void Check(HeartbeatContext context)
        {
            ran.Add($"guard {order}");
            check?.Invoke(context);
        }
    }

    private static (CachedGameState State, PartsSource Source, GameStateGeneration Generation) NewState(MainPlayer? player = null)
    {
        var source = new PartsSource { Player = player };
        // (The replayed parts never reach the game data: an empty one does.)
        var data = (GameDatabase)RuntimeHelpers.GetUninitializedObject(typeof(GameDatabase));
        var reader = new GameReader(new GameProcess(new NoMemory()), data, default(GameOffsets)) { Source = source };
        var generation = new GameStateGeneration();
        return (new CachedGameState(reader, generation), source, generation);
    }

    private static MainPlayer Alive(AreaId area = AreaId.BloodMoor, int x = 100, int y = 100, int life = 50) =>
        new() { Area = area, Position = new Point(x, y), Stats = new StatList([new Stat(StatId.Life, life)]) };

    // (run3084, 18:20:21: leaving the game, the survival guard's hazard read beat again inside the beat; the game was gone by
    // then, and "Not in a game any more" out of the inner beat stopped the bot.)
    [Fact]
    public void A_read_inside_a_beat_takes_its_player_and_beats_no_more()
    {
        var (state, source, _) = NewState(Alive());
        var ran = new List<string>();
        HeartbeatPlayer? player = null;
        MainPlayer? inside = null;
        var heartbeat = new Heartbeat([new Probe(1, ran, _ =>
        {
            source.Player = null; // (the game left meanwhile)
            inside = player!.Player();
        })], state);
        player = new HeartbeatPlayer(state, heartbeat);
        var outside = state.Player;

        // (The wait's beat, as WaitHeartbeat begins it: their player read first.)
        heartbeat.Beat(heartbeat.NewContext(outside));

        Assert.Equal(["guard 1"], ran);
        Assert.Same(outside, inside);
        Assert.Null(Heartbeat.CurrentOnThisThread);
    }

    // (run3258 18:54:18, run3273 19:00:43: as the character left a game, the survival guard read the act map and the belt's plan; the
    // game was gone, and the throw ended the leave and the bot.)
    [Fact]
    public void A_beat_whose_game_ends_under_it_ends_and_a_read_after_it_still_stops()
    {
        var (state, source, _) = NewState(Alive());
        var ran = new List<string>();
        var heartbeat = new Heartbeat([new Probe(1, ran, _ => { source.Player = null; throw new NotInGameException(); }), new Probe(2, ran)], state);

        heartbeat.Beat(heartbeat.NewContext(state.Player));

        Assert.Equal(["guard 1"], ran);
        state.Invalidate();
        Assert.Throws<NotInGameException>(() => state.Player);
    }

    // (run2953, 08:15:16: the survival watch's safe-landing search read them through a HeartbeatPlayer on its own thread;
    // the survival guard threw a flight there, nothing caught it, and the bot exited.)
    [Fact]
    public void A_read_on_a_watchers_thread_runs_no_guard_and_leaves_the_flows_last_beat()
    {
        var (state, _, _) = NewState(Alive());
        var ran = new List<string>();
        var heartbeat = new Heartbeat([new Probe(1, ran, _ => throw new LowLifeException("Life is at 10%."))], state);
        var player = new HeartbeatPlayer(state, heartbeat);
        var before = heartbeat.LastBeat;
        MainPlayer? read = null;
        var thread = new Thread(() =>
        {
            Heartbeat.WatchOnThisThread();
            read = player.Player();
        });
        thread.Start();
        thread.Join();
        Assert.NotNull(read);
        Assert.Empty(ran);
        Assert.Equal(before, heartbeat.LastBeat);
        Assert.Throws<LowLifeException>(() => player.Player()); // the flow's own read still runs it
    }

    [Fact]
    public void State_ReadsEachPartOnceAGeneration()
    {
        var (state, source, generation) = NewState(Alive());
        _ = state.Player;
        _ = state.Player;
        _ = state.Menus;
        _ = state.Menus;
        Assert.Equal(1, source.Reads["MainPlayer"]);
        Assert.Equal(1, source.Reads["Menus"]);

        source.Player = Alive(x: 120);
        Assert.Equal(100, state.Player.Position.X); // the same generation: the cached player
        generation.Advance();
        Assert.Equal(120, state.Player.Position.X);
        Assert.Equal(2, source.Reads["MainPlayer"]);

        state.Invalidate();
        Assert.Equal(generation.Current, state.Generation);
        _ = state.Player;
        Assert.Equal(3, source.Reads["MainPlayer"]);
        _ = state.Monsters;
        _ = state.Objects;
        _ = state.Quests;
        _ = state.Inventory;
        _ = state.Snapshot;
        Assert.All(["Monsters", "Objects", "Quests", "Inventory", "Snapshot"], part => Assert.Equal(1, source.Reads[part]));
    }

    [Fact]
    public void State_WithoutAGame_StopsAsBotPlayerDid()
    {
        var (state, _, _) = NewState(player: null);
        var stop = Assert.ThrowsAny<AutomationStoppedException>(() => state.Player);
        Assert.IsType<NotInGameException>(stop);
        Assert.Equal("Not in a game any more.", stop.Message);
        Assert.Null(state.PlayerOrNull);
    }

    [Fact]
    public async Task ClockWaitsAndInputs_MoveTheGenerationOn()
    {
        var generation = new GameStateGeneration();
        var clock = new GameClock(TimeProvider.System, generation: generation);
        clock.Sleep(TimeSpan.Zero, "test");
        Assert.Equal(1, generation.Current);
        clock.Sleep(TimeSpan.FromMilliseconds(1), "test");
        Assert.Equal(2, generation.Current);
        await clock.DelayAsync(TimeSpan.FromMilliseconds(1), "test");
        Assert.Equal(3, generation.Current);

        var sent = new Golden.RecordingGameInput();
        var input = new InstrumentedGameInput(sent, generation);
        input.AimAt((10, 10));
        Assert.Equal(3, generation.Current); // aiming sends nothing
        input.LeftClick();
        input.RightClick();
        input.ShiftLeftClick();
        input.RightClickStandingStill();
        input.PressKey(0x41);
        input.ShiftPressKey(0x31);
        input.TypeText("5");
        Assert.Equal(42, input.Peek((1, 1), () => 42));
        Assert.Equal(11, generation.Current);
        Assert.Equal(8, sent.Sent.Count);
    }

    [Fact]
    public async Task UntilAsync_OverTheState_ChecksOnceAGenerationUntilMet()
    {
        var generation = new GameStateGeneration();
        var clock = new GameClock(TimeProvider.System, generation: generation) { PollInterval = TimeSpan.FromMilliseconds(1) };
        var (state, source, _) = NewState(Alive());
        var shared = new CachedGameState(GetReader(state), generation);
        var checks = 0;
        var met = await clock.UntilAsync(shared, s =>
        {
            var there = s.Player.Area == AreaId.ColdPlains;
            if (++checks == 2)
                source.Player = Alive(AreaId.ColdPlains); // seen at the next generation, the next poll's
            return there;
        }, TimeSpan.FromMinutes(1), "the Cold Plains"); // (a cap only: a busy CI machine stood still past 5 s between two polls)
        Assert.True(met);
        Assert.Equal(3, checks);

        var never = await clock.UntilAsync(shared, _ => false, TimeSpan.FromMilliseconds(20), "never");
        Assert.False(never);
    }

    private static GameReader GetReader(CachedGameState state) =>
        (GameReader)typeof(CachedGameState).GetField("_reader", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(state)!;

    [Fact]
    public void Heartbeat_RunsTheGuardsInOrder_OnOneReadOfThePlayer_UntilOneThrows()
    {
        var (state, source, _) = NewState(Alive());
        var ran = new List<string>();
        var heartbeat = new Heartbeat(
        [
            new Probe(300, ran, c => _ = c.Player),
            new Probe(100, ran),
            new Probe(200, ran, c => _ = c.Player),
            new Probe(400, ran, _ => throw new AutomationStoppedException("stop")),
            new Probe(500, ran),
        ], state);
        Assert.Equal(DateTimeOffset.MinValue, heartbeat.LastBeat);
        state.Invalidate();
        Assert.Throws<AutomationStoppedException>(heartbeat.Beat);
        Assert.Equal(["guard 100", "guard 200", "guard 300", "guard 400"], ran);
        Assert.Equal(1, source.Reads["MainPlayer"]);
        Assert.NotEqual(DateTimeOffset.MinValue, heartbeat.LastBeat);
    }

    [Fact]
    public void StopKey_StopsBeforeTheGameIsRead()
    {
        var (state, source, _) = NewState(Alive());
        var key = new Key();
        var heartbeat = new Heartbeat([new DeathGuard(new AutomationEventBus()), new StopKeyGuard(key)], state);
        heartbeat.Beat();
        key.IsPressed = true;
        state.Invalidate();
        var stop = Assert.Throws<AutomationStoppedException>(heartbeat.Beat);
        Assert.Equal("End pressed.", stop.Message);
        Assert.Equal(1, source.Reads["MainPlayer"]); // the second beat stopped before reading
    }

    [Fact]
    public void DeathGuard_PublishesThenThrows_UnlessSuspended()
    {
        var (state, source, _) = NewState(Alive(life: 0));
        var events = new AutomationEventBus();
        var seen = new List<AutomationEvent>();
        events.Subscribe<AutomationEvent>(seen.Add);
        var guard = new DeathGuard(events);
        var died = Assert.Throws<CharacterDiedException>(() => guard.Check(new HeartbeatContext(state, DateTimeOffset.UtcNow)));
        Assert.Equal(AreaId.BloodMoor, died.Area);
        Assert.Equal(new Point(100, 100), died.Position);
        Assert.Equal($"Died in {AreaId.BloodMoor} at {new Point(100, 100)}.", died.Message);
        Assert.Equal([new CharacterDied(AreaId.BloodMoor, new Point(100, 100))], seen);

        // No life stat at all is dead too (a dead character's list has none left).
        source.Player = new MainPlayer { Area = AreaId.BloodMoor };
        state.Invalidate();
        Assert.Throws<CharacterDiedException>(() => guard.Check(new HeartbeatContext(state, DateTimeOffset.UtcNow)));

        // In no level yet (the game loading), without a stat: not dead.
        source.Player = new MainPlayer { Area = AreaId.None };
        state.Invalidate();
        guard.Check(new HeartbeatContext(state, DateTimeOffset.UtcNow));
        source.Player = new MainPlayer { Area = AreaId.BloodMoor };
        state.Invalidate();

        guard.Suspended = true;
        guard.Check(new HeartbeatContext(state, DateTimeOffset.UtcNow));
        source.Player = Alive(life: 1);
        state.Invalidate();
        guard.Suspended = false;
        guard.Check(new HeartbeatContext(state, DateTimeOffset.UtcNow));
        Assert.Equal(2, seen.Count);
    }

    [Fact]
    public void AreaArrival_PublishesOnceAnArea()
    {
        var (state, source, _) = NewState(Alive());
        var events = new AutomationEventBus();
        var seen = new List<AreaEntered>();
        events.Subscribe<AreaEntered>(seen.Add);
        var guard = new AreaArrivalGuard(events);
        var at = new DateTimeOffset(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);
        Assert.Null(guard.LastArea);
        guard.Check(new HeartbeatContext(state, at));
        guard.Check(new HeartbeatContext(state, at.AddSeconds(1)));
        Assert.Equal(AreaId.BloodMoor, guard.LastArea);
        Assert.Equal(at.UtcDateTime, guard.ArrivedAt);
        guard.ArrivedAt = null;
        source.Player = Alive(AreaId.ColdPlains);
        state.Invalidate();
        guard.Check(new HeartbeatContext(state, at.AddSeconds(2)));
        Assert.Equal([new AreaEntered(AreaId.BloodMoor), new AreaEntered(AreaId.ColdPlains)], seen);
        Assert.Equal(at.AddSeconds(2).UtcDateTime, guard.ArrivedAt);
    }

    // Bot.cs's WatchForStuck before stage 16, verbatim but for the time (given) and its end (returned, not thrown).
    private sealed class OldStuckRule(DateTime start, Func<string> step)
    {
        public static readonly TimeSpan StuckLimit = TimeSpan.FromMinutes(5);

        private const int StuckBox = 25; // subtiles either way from where the character settled: 10 tiles across
        private (AreaId Area, Point At) _settled;
        private DateTime _settledSince = start;
        private DateTime _lastSeen = start;

        public string? WatchForStuck(MainPlayer player, DateTime now)
        {
            var away = now - _lastSeen > TimeSpan.FromSeconds(30);
            _lastSeen = now;
            if (away || player.Area != _settled.Area
                || Math.Abs(player.Position.X - _settled.At.X) > StuckBox || Math.Abs(player.Position.Y - _settled.At.Y) > StuckBox)
            {
                _settled = (player.Area, player.Position);
                _settledSince = now;
                return null;
            }

            if (now - _settledSince <= StuckLimit)
                return null;
            var message = $"Stuck: within 10 tiles of {_settled.At} in {player.Area} for {(now - _settledSince).TotalMinutes:F0} minutes (doing: {step()}).";
            _settledSince = now; // (the screenshot below reads the player again)
            return message;
        }
    }

    [Fact]
    public void StuckWatchdog_StopsWhenAndAsWatchForStuckDid()
    {
        var reporter = new ActivityReporter { Step = "opening the door to the Tower Cellar" };
        var differing = new List<string>();
        var stops = 0;
        for (var seed = 0; seed < 200; seed++)
        {
            var random = new Random(seed);
            var time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 11, 10, 0, 0, TimeSpan.Zero));
            var events = new AutomationEventBus();
            var published = new List<string>();
            events.Subscribe<CharacterStuck>(e => published.Add(e.Message));
            var watchdog = new StuckWatchdog(events, reporter, time: time);
            var old = new OldStuckRule(time.GetUtcNow().UtcDateTime, () => reporter.Step);
            var (state, source, _) = NewState(Alive());
            var (x, y, area) = (100, 100, AreaId.BloodMoor);
            for (var beat = 0; beat < 400; beat++)
            {
                // Mostly small moves round one spot, now and then a step away, an area change or a long gap.
                var roll = random.Next(100);
                time.Advance(roll < 3 ? TimeSpan.FromSeconds(31 + random.Next(60)) : TimeSpan.FromSeconds(random.Next(1, 8)));
                if (roll is >= 3 and < 5)
                    (x, y) = (x + random.Next(-40, 41), y + random.Next(-40, 41));
                else if (roll == 5)
                    area = area == AreaId.BloodMoor ? AreaId.ColdPlains : AreaId.BloodMoor;
                source.Player = Alive(area, x + random.Next(-14, 15), y + random.Next(-14, 15));
                state.Invalidate();
                var now = time.GetUtcNow();
                var expected = old.WatchForStuck(source.Player, now.UtcDateTime);
                string? got = null;
                try
                {
                    watchdog.Check(new HeartbeatContext(state, now));
                }
                catch (AutomationStoppedException stop)
                {
                    got = stop.Message;
                    Assert.Equal(stop.Message, published[^1]);
                }

                if (expected != got)
                    differing.Add($"seed {seed}, beat {beat}: {expected ?? "no stop"} / {got ?? "no stop"}");
                if (got is not null)
                    stops++;
            }
        }

        Assert.Empty(differing);
        Assert.True(stops > 0, "no case reached the five minutes");
    }

    // (Madawc from 100 % to 11 % in one place, and the game left as "stuck": run4548 22:05:13-22:10:44, 30 December 2026.)
    [Theory]
    [InlineData(MonsterType.SuperUnique, true, false)]
    [InlineData(MonsterType.SuperUnique, false, true)] // nothing taken off it: a fight that goes nowhere
    [InlineData(MonsterType.Normal, true, true)]
    public void A_long_fight_that_a_boss_is_losing_is_no_standstill(MonsterType type, bool loses, bool stops)
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 30, 22, 5, 0, TimeSpan.Zero));
        var watchdog = new StuckWatchdog(new AutomationEventBus(), new ActivityReporter(), time: time);
        var (state, source, _) = NewState(Alive());
        var stopped = false;
        for (var second = 0; second < 480 && !stopped; second += 5)
        {
            time.Advance(TimeSpan.FromSeconds(5));
            // (A point of its life every fifteen seconds.)
            source.Monsters = [new Monster { Id = new UnitId(7), Type = type, Stats = new StatList([new Stat(StatId.Life, loses ? 100 - second / 15 : 100)]) }];
            state.Invalidate();
            stopped = Record.Exception(() => watchdog.Check(new HeartbeatContext(state, time.GetUtcNow()))) is AutomationStoppedException;
        }

        Assert.Equal(stops, stopped);
    }

    // What a death costs, for the log: their experience just before it and once back to life.
    [Fact]
    public void The_death_guard_keeps_their_experience_from_before_the_death()
    {
        var guard = new DeathGuard(new AutomationEventBus());
        var (state, _, _) = NewState(Alive());
        void Beat(int life, int experience) => guard.Check(new HeartbeatContext(state, DateTimeOffset.UtcNow,
            new MainPlayer { Area = AreaId.BloodMoor, Stats = new StatList([new Stat(StatId.Life, life), new Stat(StatId.Experience, experience)]) }));
        Beat(10, 900);
        Beat(10, 1_000);
        Assert.Throws<CharacterDiedException>(() => Beat(0, 950));
        Beat(10, 950);
        Beat(10, 990);
        Assert.Equal((990u, 1_000u, 950u), guard.Experience);
    }
}
